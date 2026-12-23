; The installer. Build it with tools\build-installer.ps1, which passes Version, Source, and Dev for the development version.
;
; Per user, no administrator rights. An update is the same installer run again: it closes Cadence, replaces the files and
; starts it again. Silent: /VERYSILENT /SUPPRESSMSGBOXES /NORESTART (exit code 0 = installed; see "Setup Exit Codes" in
; the Inno Setup help).

; These can't change after the first release (see AppPaths.cs, which has the same names). Uninstall key, folder and
; shortcut follow from them.
#ifdef Dev
  #define Name "Cadence (Dev)"
  #define InternalName "Cadence-Dev"
  #define Id "32D4128D-0F4E-46B2-940C-86B3A0295670"
  #define AppUserModelId "RegulaSmegula.Cadence.Dev"
  #define ToastClsid "B8F73898-089E-48EC-A572-864E4EC7771D"
#else
  #define Name "Cadence"
  #define InternalName "Cadence"
  #define Id "FB0C9688-5ABF-4741-89D3-36E889846C65"
  #define AppUserModelId "RegulaSmegula.Cadence"
  #define ToastClsid "77CB84FD-83DD-45D9-9947-CAEAFD324FF3"
#endif
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{{#Id}}
AppName={#Name}
AppVersion={#Version}
AppVerName={#Name} {#Version}
AppPublisher=Storm A. Zaal
AppPublisherURL=https://github.com/RegulaSmegula/Cadence
AppCopyright=© 2026 Storm A. Zaal
VersionInfoVersion={#Version}
UninstallDisplayName={#Name}
UninstallDisplayIcon={app}\Assets\AppIcon.ico
PrivilegesRequired=lowest
; Not %LOCALAPPDATA%\Cadence: that is the user's data, which stays when the app goes.
DefaultDirName={userpf}\{#Name}
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
MinVersion=10.0.22621
SetupMutex={#InternalName}.Setup
; Our own programs are closed in PrepareToInstall; this is for whatever else holds a file.
CloseApplications=force
RestartApplications=no
; The app would inherit it when Setup starts it, and then not follow links in the path of the data folder. It protects
; installers with administrator rights, which this one doesn't have.
RedirectionGuard=no

WizardStyle=modern dynamic windows11 hidebevels
SetupIconFile=..\src\Cadence.App\Assets\AppIcon.ico
WizardImageFile=side-light.png
WizardImageFileDynamicDark=side-dark.png
WizardSmallImageFile=small-light.png
WizardSmallImageFileDynamicDark=small-dark.png
; First page, progress, done.
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
OutputBaseFilename={#InternalName}-Setup-{#Version}
Compression=lzma2/max
SolidCompression=yes

[Messages]
WelcomeLabel1=Welcome to {#Name}
WelcomeLabel2=Your whole week in one window: to-dos, projects, planning and time tracking.%n%nThis installs version {#Version} for you only. If {#Name} is already installed, it is updated, and your data and settings stay as they are.%n%nCadence is free and open source. It includes components of Microsoft and others; by installing it you accept their licence terms, which are in the "licenses" folder of the app.
FinishedHeadingLabel={#Name} is ready
FinishedLabel=You'll find it in the Start menu, and as an icon next to the clock. It starts with Windows; you can turn that off in its settings.
FinishedLabelNoIcons=You'll find it in the Start menu, and as an icon next to the clock.
ClickNext=
ClickFinish=
ConfirmUninstall=Do you want to remove %1?%n%nYour tasks, projects and settings are kept.

[Files]
Source: "{#Source}\*"; Excludes: "*.pdb,*.winmd"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{userprograms}\{#Name}"; Filename: "{app}\Cadence.Tray.exe"; IconFilename: "{app}\Assets\AppIcon.ico"; Comment: "To-dos, projects, planning and time tracking"; AppUserModelID: "{#AppUserModelId}"; AppUserModelToastActivatorCLSID: "{#ToastClsid}"

[Registry]
; Start with Windows: on at the first install, the user's choice after that (Settings → Startup in the app). An entry that is
; there is written again: up to 0.12 it had no --startup.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#Name}"; ValueData: """{app}\Cadence.Tray.exe"" --startup"; Check: StartsWithWindows

[Run]
Filename: "{app}\Cadence.Tray.exe"; Parameters: "--open"; Description: "Open {#Name}"; Flags: postinstall nowait skipifsilent
; A silent update puts back what was there.
Filename: "{app}\Cadence.Tray.exe"; Parameters: "{code:OpenAgain}"; Flags: nowait; Check: StartAgainSilently

[UninstallRun]
Filename: "{app}\Cadence.Tray.exe"; Parameters: "--exit"; RunOnceId: "exit"

[Code]
var
  FirstInstall, TrayWasRunning, DashboardWasOpen, BackedUp, Installed: Boolean;

function InstalledVersion(var Version: String): Boolean;
begin
  Result := RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#Id}}_is1', 'DisplayVersion', Version);
end;

function InitializeSetup: Boolean;
var
  Old: String;
  OldPacked, NewPacked: Int64;
begin
  Result := True;
  FirstInstall := not InstalledVersion(Old);
  { An older version might not understand the data of a newer one. }
  if not FirstInstall and StrToVersion(Old, OldPacked) and StrToVersion('{#Version}', NewPacked)
    and (ComparePackedVersion(OldPacked, NewPacked) > 0) then
  begin
    SuppressibleMsgBox('{#Name} ' + Old + ' is installed, which is newer than this version ({#Version}).' + #13#10#13#10
      + 'To go back to an older version, uninstall {#Name} first. Your data is kept.', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function StartsWithWindows: Boolean;
begin
  Result := FirstInstall or RegValueExists(HKCU, '{#RunKey}', '{#Name}');
end;

function CopyFolder(Source, Target: String): Boolean;
var
  ExitCode: Integer;
begin
  { robocopy: below 8 is success. /IS /IT: also files with the same size and time, which can still be of another version. }
  Result := Exec(ExpandConstant('{sys}\robocopy.exe'), '"' + Source + '" "' + Target + '" /MIR /IS /IT /R:2 /W:1', '', SW_HIDE, ewWaitUntilTerminated, ExitCode)
    and (ExitCode < 8);
  if not Result then Log('Could not copy ' + Source + ' to ' + Target + ': ' + IntToStr(ExitCode));
end;

{ Closes a running Cadence with the version that is installed now. It saves, and a running timer goes on after the update. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if CheckForMutexes('Local\{#InternalName}.Tray') then TrayWasRunning := True;
  if CheckForMutexes('Local\{#InternalName}.App') then DashboardWasOpen := True;
  if FileExists(ExpandConstant('{app}\Cadence.Tray.exe')) then
    if not Exec(ExpandConstant('{app}\Cadence.Tray.exe'), '--exit-for-update', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
      Log('Could not run --exit-for-update: ' + SysErrorMessage(ExitCode));
  { Setup doesn't put back files it has replaced when it fails halfway; see DeinitializeSetup. }
  if not FirstInstall and DirExists(ExpandConstant('{app}')) then
  begin
    BackedUp := CopyFolder(ExpandConstant('{app}'), ExpandConstant('{tmp}\previous'));
    if not BackedUp then Result := 'The version that is installed now could not be kept safe, so nothing was changed.';
  end;
end;

function StartAgainSilently: Boolean;
begin
  Result := WizardSilent and (TrayWasRunning or DashboardWasOpen);
end;

function OpenAgain(Param: String): String;
begin
  if DashboardWasOpen then Result := '--open' else Result := '--background';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpWelcome then WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then Installed := True;
end;

{ An update that didn't happen: put the old version back, and start it again if it was closed for this. }
procedure DeinitializeSetup;
var
  ExitCode: Integer;
begin
  if BackedUp and not Installed then CopyFolder(ExpandConstant('{tmp}\previous'), ExpandConstant('{app}'));
  if (TrayWasRunning or DashboardWasOpen) and not Installed then
    Exec(ExpandConstant('{app}\Cadence.Tray.exe'), OpenAgain(''), '', SW_SHOWNORMAL, ewNoWait, ExitCode);
end;

{ What the app itself registered (Tray/Reminder.cs, App/Services/Autostart.cs) and what Windows keeps with it. Not the data. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then exit;
  RegDeleteValue(HKCU, '{#RunKey}', '{#Name}');
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', '{#Name}');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\{#AppUserModelId}');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\CLSID\{{#ToastClsid}}');
end;
