; Inno Setup script of the DuplexPrint setup: the desktop app in Program Files, a
; "DuplexPrint" printer that any program can print to, a tray agent that receives those
; jobs, and starting with Windows. docs/INSTALLED_EDITION.md describes every change.
;
; Built by scripts/Package-Setup.ps1, which passes:
;   /DAppVersion=X.Y.Z         version
;   /DSourceDir=<folder>       published app (scripts/Package.ps1 -NoPortableMarker)
;   /DOutputDir, /DOutputName  output location
;
; What it changes on the computer:
;   1. Copies the app to C:\Program Files\DuplexPrint, with the installed.mode marker.
;   2. Creates the printer "DuplexPrint": built-in driver "Microsoft Print To PDF",
;      Local Port \\.\pipe\DuplexPrint (setup-helper.ps1 InstallPrinter).
;   3. For the user who ran the setup: starts DuplexPrint in the tray and, unless the
;      task is unticked, adds it to that user's "start with Windows" (HKCU Run) list.
;   4. Start menu shortcut, optional desktop shortcut, Settings > Apps entry.
; Uninstall reverses all of it; per-user settings and received documents are kept.

#ifndef AppVersion
  #error AppVersion must be defined (/DAppVersion=1.0.3)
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
; Held by the running installed copy (App.xaml.cs).
#define AppMutexName "Local\DuplexPrint.Application.Installed"

[Setup]
; Never change AppId: it links upgrades and the uninstaller to earlier installs.
AppId={{0B7E4C2A-58D1-4F6B-A3E9-2D61C8F47B90}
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
DisableDirPage=auto
DisableProgramGroupPage=yes
; Creating a printer is a machine-wide change, so the setup needs administrator rights.
PrivilegesRequired=admin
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
; The running tray agent is asked to exit in PrepareToInstall instead.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "hu"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
hu.StartupTask=Indítás a Windows-szal (a tálcán várja a nyomtatást)
en.StartupTask=Start with Windows (waits for print jobs in the tray)
hu.CreatingPrinter=A DuplexPrint nyomtató létrehozása...
en.CreatingPrinter=Creating the DuplexPrint printer...
hu.PrinterFailed=A DuplexPrint nyomtató nem hozható létre. Az alkalmazás ettől még használható: a PDF-et kézzel is kiválaszthatod.%n%nRészletek (%1):%n%2
en.PrinterFailed=The DuplexPrint printer could not be created. The app still works: you can choose a PDF manually.%n%nDetails (%1):%n%2
hu.StillRunning=A DuplexPrint még fut, valószínűleg egy nyitott nyomtatási feladat miatt.%n%nFejezd be vagy zárd be a feladatot, lépj ki a tálcaikonról (jobb kattintás, Kilépés), majd indítsd újra a telepítőt.
en.StillRunning=DuplexPrint is still running, probably because a print job is open.%n%nFinish or close the job, exit from the tray icon (right-click, Exit), then run the setup again.
hu.Launch=DuplexPrint megnyitása
en.Launch=Open DuplexPrint

[Tasks]
Name: "startup"; Description: "{cm:StartupTask}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Leftovers of the unreleased MSIX-based 1.0.3 test setup that used the same AppId.
Type: files; Name: "{app}\DuplexPrint.msix"
Type: files; Name: "{app}\DuplexPrint.cer"
Type: files; Name: "{app}\install-package.ps1"
Type: filesandordirs; Name: "{app}\logs"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "installed.mode"; DestDir: "{app}"; Flags: ignoreversion
Source: "setup-helper.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:Launch}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallDelete]
; Written by setup-helper.ps1, so Inno does not track it.
Type: files; Name: "{app}\setup.log"

[Code]
function PowerShell(): String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

function RunHelperFor(Action, AppDir: String; var Output: String): Integer;
var
  Log: AnsiString;
begin
  { Elevated and hidden; setup-helper.ps1 appends what it did to setup.log. }
  if not Exec(PowerShell(), ExpandConstant('-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "{app}\setup-helper.ps1" -Action ') + Action +
    ' -AppDir "' + RemoveBackslashUnlessRoot(AppDir) + ExpandConstant('" -Log "{app}\setup.log"'), '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := -1;
  if LoadStringFromFile(ExpandConstant('{app}\setup.log'), Log) then Output := String(Log) else Output := '';
end;

function RunHelper(Action: String; var Output: String): Integer;
begin
  Result := RunHelperFor(Action, ExpandConstant('{app}'), Output);
end;

function WaitForExit(Seconds: Integer): Boolean;
var
  I: Integer;
begin
  Result := True;
  for I := 1 to Seconds * 4 do
  begin
    if not CheckForMutexes('{#AppMutexName}') then Exit;
    Sleep(250);
  end;
  Result := not CheckForMutexes('{#AppMutexName}');
end;

procedure AskRunningAppToExit(AsOriginalUser: Boolean);
var
  ResultCode: Integer;
  Exe: String;
begin
  { A second start with --exit asks the running tray agent to quit; with an open print job it asks the user first. }
  Exe := ExpandConstant('{app}\{#AppExe}');
  if not FileExists(Exe) then Exit;
  if AsOriginalUser then
    ExecAsOriginalUser(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
  else
    Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure RemoveLegacyPerUserInstall();
var
  Key, Uninstaller, Location, Output: String;
  ResultCode: Integer;
begin
  { DuplexPrint 1.0.2 shipped a per-user installer of the plain desktop app. Its uninstaller
    waits, invisibly, while that app runs, and the app has no --exit: end it first, and
    suppress the uninstaller's message boxes so that it can never wait for a click. }
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6C1B0E7A-3D5F-4B8E-9A21-D7C4F2B9E153}_is1';
  if not RegQueryStringValue(HKCU, Key, 'QuietUninstallString', Uninstaller) then Exit;
  if RegQueryStringValue(HKCU, Key, 'InstallLocation', Location) and (Location <> '') then
    RunHelperFor('StopApp', Location, Output);
  ExecAsOriginalUser(ExpandConstant('{cmd}'), '/c "' + Uninstaller + ' /SUPPRESSMSGBOXES /NORESTART"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Output: String;
begin
  Result := '';
  AskRunningAppToExit(True);
  if not WaitForExit(20) then
  begin
    if WizardSilent() then
      RunHelper('StopApp', Output)
    else
      Result := CustomMessage('StillRunning');
  end;
end;

procedure StartAgent();
var
  ResultCode: Integer;
  Parameters: String;
begin
  { As the user who started the setup, not the elevated account: the tray icon and the
    "start with Windows" entry belong to that user. }
  if WizardIsTaskSelected('startup') then
    Parameters := '--background --register-startup'
  else
    Parameters := '--background --unregister-startup';
  ExecAsOriginalUser(ExpandConstant('{app}\{#AppExe}'), Parameters, '', SW_SHOWNORMAL, ewNoWait, ResultCode);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Output: String;
begin
  if CurStep = ssPostInstall then
  begin
    { After the files are copied, so that setup-helper.ps1 is available. }
    RemoveLegacyPerUserInstall();
    WizardForm.StatusLabel.Caption := CustomMessage('CreatingPrinter');
    Code := RunHelper('InstallPrinter', Output);
    if Code <> 0 then
      SuppressibleMsgBox(FmtMessage(CustomMessage('PrinterFailed'), [IntToStr(Code), Output]), mbError, MB_OK, IDOK);
    StartAgent();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Output: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Ask politely, then end any copy that is left (other users, or a declined prompt). }
    AskRunningAppToExit(False);
    WaitForExit(15);
    RunHelper('StopApp', Output);
    RunHelper('RemovePrinter', Output);
    RunHelper('RemoveStartupEntries', Output);
  end;
end;
