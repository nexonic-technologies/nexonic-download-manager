; Builds NexonicDownloadManager-Setup-<version>.exe (per-user install, no admin rights needed).
#define Version GetEnv("NDM_VERSION")
[Setup]
AppId={{6F1C2E4B-8B7D-4C55-9E2A-3D9B1F0A7C21}
AppName=Nexonic Download Manager
AppVersion={#Version}
AppPublisher=Nexonic Technologies
AppPublisherURL=https://nexonictechnologies.com
AppSupportURL=https://github.com/nexonic-technologies/nexonic-download-manager/issues
AppUpdatesURL=https://github.com/nexonic-technologies/nexonic-download-manager/releases/latest
AppCopyright=Copyright (c) 2026 Nexonic Technologies. MIT OR Apache-2.0.
LicenseFile=..\packaging\TERMS.txt
DefaultDirName={localappdata}\Programs\Nexonic Download Manager
DefaultGroupName=Nexonic Download Manager
PrivilegesRequired=lowest
OutputDir=..\build
#define Arch GetEnv("NDM_ARCH")
#if Arch == "arm64"
OutputBaseFilename=NexonicDownloadManager-Setup-{#Version}-arm64
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
OutputBaseFilename=NexonicDownloadManager-Setup-{#Version}
ArchitecturesInstallIn64BitMode=x64compatible
#endif
SetupIconFile=App\app.ico
UninstallDisplayIcon={app}\NexonicDownloadManager.exe
Compression=lzma2/ultra64
LZMAUseSeparateProcess=yes
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=yes

[InstallDelete]
; The one-file video engine of versions before 0.18.0 (now the yt-dlp folder).
Type: files; Name: "{app}\yt-dlp.exe"
Type: filesandordirs; Name: "{app}\yt-dlp"
; The engine folder shipped up to 0.25 (the app now downloads the engine the first time a video is saved).
Type: filesandordirs; Name: "{app}\video-engine"
; Files of versions up to 0.44 that are no longer part of the app (see windows\App\App.csproj and windows\build.ps1).
Type: files; Name: "{app}\Firefox Add-on.xpi"
Type: files; Name: "{app}\System.Windows.Controls.Ribbon.dll"
Type: files; Name: "{app}\PresentationFramework.Luna.dll"
Type: files; Name: "{app}\PresentationFramework.Aero.dll"
Type: files; Name: "{app}\PresentationFramework.Royale.dll"
Type: files; Name: "{app}\UIAutomationClient.dll"
Type: files; Name: "{app}\UIAutomationClientSideProviders.dll"
Type: files; Name: "{app}\clrgc.dll"
Type: files; Name: "{app}\clrgcexp.dll"

[Files]
Source: "..\build\win\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\Nexonic Download Manager"; Filename: "{app}\NexonicDownloadManager.exe"
Name: "{userdesktop}\Nexonic Download Manager"; Filename: "{app}\NexonicDownloadManager.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"
Name: "addtopath"; Description: "Add the ndm command to the command line"

[Registry]
; Open .torrent files and magnet links with the app. Another program's existing handler is never replaced: then the app
; only appears under "Open with".
Root: HKCU; Subkey: "Software\Classes\NexonicDownloadManager.torrent"; ValueType: string; ValueData: "BitTorrent file"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\NexonicDownloadManager.torrent\DefaultIcon"; ValueType: string; ValueData: "{app}\NexonicDownloadManager.exe,0"
Root: HKCU; Subkey: "Software\Classes\NexonicDownloadManager.torrent\shell\open\command"; ValueType: string; ValueData: """{app}\NexonicDownloadManager.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\.torrent\OpenWithProgids"; ValueType: string; ValueName: "NexonicDownloadManager.torrent"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.torrent"; ValueType: string; ValueData: "NexonicDownloadManager.torrent"; Check: TorrentFree; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\magnet"; ValueType: string; ValueData: "URL:Magnet link"; Check: MagnetFree; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\magnet"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""; Check: MagnetFree
Root: HKCU; Subkey: "Software\Classes\magnet\shell\open\command"; ValueType: string; ValueData: """{app}\NexonicDownloadManager.exe"" ""%1"""; Check: MagnetFree
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}"; Tasks: addtopath; Check: NeedsAddPath(ExpandConstant('{app}'))

[Code]
var
  TorrentIsFree, MagnetIsFree: Boolean;

{ Decided once before anything is written: free when nothing handles it yet, or when it is already this app. }
function InitializeSetup(): Boolean;
var
  S: string;
begin
  TorrentIsFree := True;
  if RegQueryStringValue(HKEY_CLASSES_ROOT, '.torrent', '', S) then
    TorrentIsFree := (S = '') or (CompareText(S, 'NexonicDownloadManager.torrent') = 0);
  MagnetIsFree := True;
  if RegQueryStringValue(HKEY_CLASSES_ROOT, 'magnet\shell\open\command', '', S) then
    MagnetIsFree := (S = '') or (Pos('nexonicdownloadmanager', Lowercase(S)) > 0);
  Result := True;
end;

function TorrentFree(): Boolean;
begin
  Result := TorrentIsFree;
end;

function MagnetFree(): Boolean;
begin
  Result := MagnetIsFree;
end;

function NeedsAddPath(Dir: string): Boolean;
var
  Path: string;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', Path) then
  begin
    Result := True;
    exit;
  end;
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Path) + ';') = 0;
end;

[Run]
Filename: "{app}\NexonicDownloadManager.exe"; Description: "Start Nexonic Download Manager"; Flags: nowait postinstall skipifsilent
; In-app updates run the setup quietly: open the new version again afterwards.
Filename: "{app}\NexonicDownloadManager.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[Messages]
FinishedLabel=Thank you for installing Nexonic Download Manager!%n%nMore tools and updates:%ngithub.com/nexonic-technologies%nnexonictechnologies.com
