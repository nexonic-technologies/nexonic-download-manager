# Builds build\win\ (app, browser helper, extension), the portable zip and the installer .exe.
# -Rid win-arm64 builds the Windows on Arm app (its own torrent engine; ffmpeg and QuickJS run through x64 emulation).
# -Stage app builds only build\win\ and -Stage package only packs it, so a release can sign the program files in
# between (see docs/CODE-SIGNING.md). The default, all, does both.
param(
  [ValidateSet("win-x64", "win-arm64")][string]$Rid = "win-x64",
  [ValidateSet("all", "app", "package")][string]$Stage = "all"
)
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")
$version = (Get-Content VERSION).Trim()
$out = "build\win"
if ($Stage -ne "package") {
  python scripts/build-torrent-native.py $Rid
  if ($LASTEXITCODE -ne 0) { throw "Native torrent engine build failed" }
  if (Test-Path build) { Remove-Item build -Recurse -Force }
  # The app and the browser helper (also the ndm command) share one .NET runtime in the app folder, as on Linux:
  # the helper adds only its own files instead of carrying a second copy of the runtime.
  $common = @("-c", "Release", "-r", $Rid, "--self-contained", "true", "-p:Version=$version")
  # The app's code is compiled ahead of time (PublishReadyToRun), so it opens faster.
  dotnet publish windows\App\App.csproj @common -p:PublishReadyToRun=true -o $out
  if ($LASTEXITCODE -ne 0) { throw "App build failed" }
  dotnet publish windows\Host\Host.csproj @common -o build\host
  if ($LASTEXITCODE -ne 0) { throw "Helper build failed" }
  foreach ($f in "nexonic-host.exe", "nexonic-host.dll", "nexonic-host.deps.json", "nexonic-host.runtimeconfig.json") {
    Copy-Item "build\host\$f" $out
  }
  # The helper uses the app's copy of the shared code; both come from the same build.
  # (Compared by version and commit: the app's copy also holds its compiled form, so the files themselves differ.)
  $built = { param($file) (Get-Item $file).VersionInfo.ProductVersion }
  if ((& $built build\host\Nexonic.Core.dll) -ne (& $built "$out\Nexonic.Core.dll")) { throw "Helper and app were built from different code" }
  Remove-Item build\host -Recurse -Force
  Get-ChildItem $out -Filter *.pdb | Remove-Item
  # Debugger and crash-dump support of the bundled .NET (only attached debuggers and dump tools use it; the app's own crash
  # reports are plain text): about 6 MB less installed.
  foreach ($f in "createdump.exe", "mscordbi.dll", "mscordaccore*.dll", "Microsoft.DiaSymReader.Native.*.dll") { Get-ChildItem $out -Filter $f | Remove-Item }
  # Small bundled ffmpeg (re-packs streamed video into .mp4), cross-built on Linux by scripts/build-ffmpeg.sh windows.
  if (Test-Path .ffmpeg-cache\windows\ffmpeg.exe) {
    Copy-Item .ffmpeg-cache\windows\ffmpeg.exe, .ffmpeg-cache\windows\ffprobe.exe $out
  } else {
    Write-Warning "No .ffmpeg-cache\windows\ffmpeg.exe: streamed video will be saved without joining picture and sound"
  }
  # QuickJS for the video engine (scripts/fetch-video-tools.sh windows .tools-cache/windows). The engine itself is not
  # shipped: the app downloads the official release the first time a video is saved (smaller installer).
  if (Test-Path .tools-cache\windows\qjs.exe) {
    Copy-Item .tools-cache\windows\qjs.exe $out
    Get-Content packaging\THIRD-PARTY-NOTICES.txt, .ffmpeg-cache\windows\NOTICE-video-tools-1.txt, .tools-cache\windows\NOTICE-video-tools-2.txt |
      Set-Content "$out\THIRD-PARTY-NOTICES.txt"
  } else {
    Write-Warning "No .tools-cache\windows\qjs.exe: some video sites will not work in this build"
  }
  Copy-Item .native-cache\sdk\$Rid\bin\nexonic_torrent.dll $out
  Copy-Item .native-cache\sdk\$Rid\notices "$out\torrent-licenses" -Recurse
  Copy-Item .native-cache\sdk\$Rid\native-components.json "$out\torrent-components.json"
  Copy-Item packaging\TERMS.txt $out
  python scripts\build-extensions.py
  if ($LASTEXITCODE -ne 0) { throw "Extension build failed" }
  Copy-Item build\extension-chrome "$out\Extension" -Recurse
  # The ndm command runs the helper in command-line mode; the installer puts this folder on the user's PATH.
  Set-Content -Path "$out\ndm.cmd" -Value "@echo off`r`n`"%~dp0nexonic-host.exe`" %*" -Encoding ascii -NoNewline
}
if ($Stage -eq "app") { Write-Host "Built $out"; exit 0 }
if (-not (Test-Path "$out\NexonicDownloadManager.exe")) { throw "Build the app folder first (-Stage app)" }
# Strongest standard zip compression (any unzip tool opens it); Compress-Archive only when 7-Zip is missing.
$suffix = if ($Rid -eq "win-arm64") { "-arm64" } else { "" }
$zip = "build\NexonicDownloadManager-$version-windows$suffix-portable.zip"
if (Test-Path $zip) { Remove-Item $zip }  # 7-Zip would add to an old zip instead of replacing it
$sevenZip = "${env:ProgramFiles}\7-Zip\7z.exe"
if (Test-Path $sevenZip) {
  & $sevenZip a -tzip -mx=9 -mfb=258 -mpass=15 -mmt=on $zip ".\$out\*" | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "Portable zip failed" }
} else { Compress-Archive -Path "$out\*" -DestinationPath $zip -CompressionLevel Optimal }
$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) { choco install innosetup -y --no-progress | Out-Null }
$env:NDM_VERSION = $version
$env:NDM_ARCH = if ($Rid -eq "win-arm64") { "arm64" } else { "x64" }
& $iscc windows\installer.iss
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
Write-Host "Built build\NexonicDownloadManager-Setup-$version$suffix.exe and the portable zip"
