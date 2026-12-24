# Installs or updates Nexonic Download Manager on Windows. In PowerShell:
#   irm https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/site/install.ps1 | iex
# Downloads the latest release from GitHub, checks it and runs the normal Setup for your user (no administrator needed).
# Saved as a file it takes options:  install.ps1 [-Portable] [-Dir <folder>] [-NoLaunch]
#   -Portable  unpack the portable version instead of running Setup
#   -Dir       folder for the portable version
#   -NoLaunch  don't open the app afterwards
param([switch]$Portable, [switch]$NoLaunch, [string]$Dir = "")

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # the progress bar makes downloads many times slower in Windows PowerShell
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$RepoUrl = "https://github.com/nexonic-technologies/nexonic-download-manager"
$ReleaseUrl = "$RepoUrl/releases/latest/download"
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\Nexonic Download Manager"

# The computer's own processor, also when PowerShell itself runs emulated.
$cpu = [Environment]::GetEnvironmentVariable("PROCESSOR_ARCHITECTURE", "Machine")
$arm = if ($cpu -eq "ARM64") { "ARM64-" } else { "" }
$name = if ($Portable) { "NexonicDownloadManager-Windows-${arm}Portable.zip" } else { "NexonicDownloadManager-Windows-${arm}Setup.exe" }

# Every file is checked against the release's SHA256SUMS.txt (the list each release publishes and signs) before it is
# opened. No list, no entry or a different checksum: nothing is installed.
function Assert-Checksum([string]$Path, [string]$AssetName, [string]$SumsPath) {
  $expected = $null
  foreach ($line in Get-Content -LiteralPath $SumsPath) {
    if ($line -match '^([0-9a-fA-F]{64})\s+\*?(.+)$' -and $Matches[2].Trim() -eq $AssetName) { $expected = $Matches[1]; break }
  }
  $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
  if (-not $expected -or $expected -ne $actual) {
    throw "The downloaded $AssetName does not match the release checksum. Nothing was installed."
  }
}

function Close-RunningApp {
  $running = @(Get-Process -Name "NexonicDownloadManager" -ErrorAction SilentlyContinue)
  if (-not $running) { return }
  Write-Host "Closing the running copy..."
  foreach ($p in $running) { $null = $p.CloseMainWindow() }
  $running | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
  # Closing the window can leave it in the tray, and Setup can't replace files that are in use.
  Get-Process -Name "NexonicDownloadManager" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep -Seconds 1
}

Write-Host "Installing Nexonic Download Manager (free and open source, MIT or Apache-2.0)."
Write-Host "By installing you agree to the Terms of Use: $RepoUrl/blob/main/TERMS.md"

$work = Join-Path ([IO.Path]::GetTempPath()) ("nexonic-" + [Guid]::NewGuid().ToString("N"))
$null = New-Item -ItemType Directory -Path $work
try {
  Write-Host "Downloading the latest version..."
  $file = Join-Path $work $name
  $sums = Join-Path $work "SHA256SUMS.txt"
  Invoke-WebRequest -Uri "$ReleaseUrl/SHA256SUMS.txt" -OutFile $sums -UseBasicParsing
  Invoke-WebRequest -Uri "$ReleaseUrl/$name" -OutFile $file -UseBasicParsing
  Assert-Checksum $file $name $sums

  Close-RunningApp
  $opened = $false
  if ($Portable) {
    if ($Dir) { $InstallDir = $Dir }
    $null = New-Item -ItemType Directory -Path $InstallDir -Force
    Expand-Archive -LiteralPath $file -DestinationPath $InstallDir -Force
  } else {
    # A quiet Setup opens the app when it is done. "-Wait" would also wait for that app to be closed, so wait for Setup only.
    $setup = Start-Process -FilePath $file -ArgumentList "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/TASKS=desktopicon,addtopath" -PassThru
    $null = $setup.Handle   # without this, Windows PowerShell forgets the exit code
    $setup.WaitForExit()
    if ($setup.ExitCode -ne 0) { throw "Setup stopped with code $($setup.ExitCode)." }
    for ($i = 0; $i -lt 10 -and -not $opened; $i++) {
      $opened = [bool](Get-Process -Name "NexonicDownloadManager" -ErrorAction SilentlyContinue)
      if (-not $opened) { Start-Sleep -Milliseconds 500 }
    }
    if ($opened -and $NoLaunch) { Close-RunningApp }
  }

  $app = Join-Path $InstallDir "NexonicDownloadManager.exe"
  if (-not (Test-Path -LiteralPath $app)) { throw "The app was not found in $InstallDir after installing." }
  Write-Host "Installed Nexonic Download Manager in $InstallDir."
  Write-Host "Browser extensions: open the app, then Options > Browsers & Command Line."
  if (-not $NoLaunch -and -not $opened) { Start-Process -FilePath $app }
} finally {
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
