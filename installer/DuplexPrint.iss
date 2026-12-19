; Inno Setup script for the DuplexPrint desktop edition.
; Built by scripts/Package-Setup.ps1, which passes:
;   /DAppVersion=<X.Y.Z>  /DSourceDir=<published app folder>  /DOutputDir=<folder>  /DOutputName=<file name without .exe>
;
; Installs per user (no administrator / UAC prompt) into
; %LOCALAPPDATA%\Programs\DuplexPrint. Settings stay in %LOCALAPPDATA%\DuplexPrint
; because the published folder has no portable.mode marker.

#ifndef AppVersion
  #error AppVersion must be defined (/DAppVersion=1.2.0)
#endif
#ifndef SourceDir
  #error SourceDir must be defined (/DSourceDir=...)
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif
#ifndef OutputName
  #define OutputName "DuplexPrint-v" + AppVersion + "-win-x64-setup"
#endif

#define AppName "DuplexPrint"
#define AppPublisher "Madár Levente (madarlevi)"
#define AppUrl "https://github.com/madarlevi/DuplexPrint"
#define AppExe "DuplexPrint.exe"

[Setup]
; Never change AppId: it links upgrades and the uninstaller to earlier installs.
AppId={{6C1B0E7A-3D5F-4B8E-9A21-D7C4F2B9E153}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
VersionInfoCompany={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
; Per-user install: no UAC prompt. An administrator can still choose an all-users install.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile={#SourceDir}\LICENSE.txt
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir={#OutputDir}
OutputBaseFilename={#OutputName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The app holds this mutex while running (App.xaml.cs, non-packaged builds).
AppMutex=DuplexPrint.Application.Portable
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "hu"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'VirtualDuplexPrinter';

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  { Remove the optional --register-startup entry, but only if it points to this install. }
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, RunKey, RunValue, Command) then
      if Pos(Lowercase(ExpandConstant('{app}\{#AppExe}')), Lowercase(Command)) > 0 then
        RegDeleteValue(HKCU, RunKey, RunValue);
end;
