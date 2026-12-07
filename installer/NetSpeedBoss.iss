; NetSpeed Boss installer (Inno Setup 6)
; Build:  ISCC.exe /DAppVersion=1.0.0 installer\NetSpeedBoss.iss   (or: build.ps1 -Installer)

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "NetSpeed Boss"
#define AppExe "NetSpeedBoss.exe"
#define AppUrl "https://github.com/merchanthasan2/NetSpeedBoss"
#define StatsEndpoint "https://netspeedboss.goatcounter.com/count"

[Setup]
AppId={{7C1E4A52-9B3D-4E8F-A6D1-2F5B8C9E0A41}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Quantum Step
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
; per-user install: no administrator rights or UAC prompt needed
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64
MinVersion=10.0
WizardStyle=modern
WizardSizePercent=100
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
LicenseFile=..\LICENSE
OutputBaseFilename=NetSpeedBoss-{#AppVersion}-Setup
Compression=lzma2/max
SolidCompression=yes
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel2=This will install [name/ver] on your computer.%n%nSee your live download and upload speed right on the taskbar, find out which apps are using your connection, and keep track of how much data you use every day and month.%n%nIt is free, open source, and needs no administrator rights.
FinishedLabel=Setup has finished installing [name].%n%nYour speed appears on the taskbar next to the clock. Drag it to move it, double-click it for the dashboard, and right-click it for options.

[Tasks]
Name: "startup"; Description: "Start {#AppName} automatically when I sign in to Windows"; GroupDescription: "Options:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Options:"; Flags: unchecked
Name: "stats"; Description: "Send one anonymous install/uninstall count (no IP, personal data, or usage logs)"; GroupDescription: "Privacy:"

[Files]
Source: "..\bin\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Live network speed on your taskbar"
Name: "{group}\{#AppName} Dashboard"; Filename: "{app}\{#AppExe}"; Parameters: "--dashboard"; Comment: "Speed graph, apps and data usage"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; same value the app's own "Start with Windows" switch uses, so both stay in sync
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NetSpeedBoss"; \
  ValueData: """{app}\{#AppExe}"" --startup"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName} now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN NetSpeedBoss /F"; Flags: runhidden; RunOnceId: "DelTask"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
var
  PrevInstalled: Boolean;

procedure SendAnonymousStat(const Ev, Title: String);
var
  Http: Variant;
begin
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(1500, 1500, 1500, 2000);
    Http.Open('GET', '{#StatsEndpoint}?p=' + Ev + '&t=' + Title + '%20v{#AppVersion}&e=true', False);
    Http.SetRequestHeader('User-Agent', 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) NetSpeedBoss/{#AppVersion}');
    Http.SetRequestHeader('Referer', 'https://merchanthasan2.github.io/NetSpeedBoss/');
    Http.Send('');
  except
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  { close a running copy so the exe can be replaced during upgrades }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  PrevOpt, NewOpt: Cardinal;
  HadOpt, OptIn: Boolean;
begin
  if CurStep = ssInstall then
    PrevInstalled := RegValueExists(HKCU, 'Software\NetSpeedBoss', 'InstalledVersion') or FileExists(ExpandConstant('{app}\unins000.exe'));
  if CurStep = ssPostInstall then
  begin
    OptIn := WizardIsTaskSelected('stats');
    if WizardSilent then
    begin
      HadOpt := RegQueryDWordValue(HKCU, 'Software\NetSpeedBoss', 'AnonymousStats', PrevOpt);
      if HadOpt and (PrevOpt = 0) then
        OptIn := False;
    end;
    NewOpt := 0;
    if OptIn then NewOpt := 1;
    RegWriteDWordValue(HKCU, 'Software\NetSpeedBoss', 'AnonymousStats', NewOpt);
    RegWriteStringValue(HKCU, 'Software\NetSpeedBoss', 'InstalledVersion', '{#AppVersion}');
    if OptIn then
    begin
      if PrevInstalled then
        SendAnonymousStat('upgrade-setup', 'Upgrade')
      else
        SendAnonymousStat('install-setup', 'Install');
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  OptVal: Cardinal;
  ShouldReport: Boolean;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'NetSpeedBoss');
    ShouldReport := RegQueryDWordValue(HKCU, 'Software\NetSpeedBoss', 'AnonymousStats', OptVal) and (OptVal <> 0);
    if ShouldReport then
      SendAnonymousStat('uninstall-setup', 'Uninstall');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\NetSpeedBoss');
  end;
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) and DirExists(ExpandConstant('{userappdata}\NetSpeedBoss')) then
    if MsgBox('Also delete your NetSpeed Boss settings and data usage history?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\NetSpeedBoss'), True, True, True);
end;
