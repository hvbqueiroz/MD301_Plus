; Build with: powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Installer
; build.ps1 passes the app version and the folder that contains the built app.
#ifndef AppVersion
  #error Build the installer with build.ps1 -Installer.
#endif
#ifndef FileVersion
  #error Build the installer with build.ps1 -Installer.
#endif
#ifndef AppBinDir
  #error Build the installer with build.ps1 -Installer.
#endif
#if Ver < EncodeVer(6, 5, 2)
  #error Inno Setup 6.5.2 or later is required.
#endif

#define AppName "MD301 Plus"
#define AppExeName "MD301Plus.exe"
#define AppUrl "https://github.com/HugoMSFT/MD301_Plus"
; Never change AppId: Windows uses it to recognize upgrades and the uninstall entry.
#define AppId "{99A44711-DF5B-403A-91B7-72707F7C2119}"
#define StartupKey "Software\Microsoft\Windows\CurrentVersion\Run"
#ifdef SigningDirectory
  #define AppFileFlags "ignoreversion sign"
#else
  #define AppFileFlags "ignoreversion"
#endif

[Setup]
AppId={{#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=HugoMSFT
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#FileVersion}
; Per-user install into %LOCALAPPDATA%\Programs: no administrator rights needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
MinVersion=10.0
; Matches the single-instance mutex in src\Program.cs, so files are never replaced while the app runs.
AppMutex=Local\MD301Plus
OutputBaseFilename=MD301Plus-Setup
SetupIconFile={#AppBinDir}\MD301Plus.ico
WizardSmallImageFile={#AppBinDir}\icon-preview.png
WizardStyle=modern
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
Compression=lzma2/max
SolidCompression=yes
#ifdef SigningDirectory
SignTool=MD301PlusSigning
SignedUninstaller=yes
SignedUninstallerDir={#SigningDirectory}
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start {#AppName} when I sign in to Windows"

[Files]
Source: "{#AppBinDir}\{#AppExeName}"; DestDir: "{app}"; Flags: {#AppFileFlags}
Source: "{#AppBinDir}\{#AppExeName}.config"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Parameters: "--settings"; Comment: "Open {#AppName} settings"

[Registry]
Root: HKCU; Subkey: "{#StartupKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExeName}"" --startup"; Flags: uninsdeletevalue; Tasks: startup
Root: HKCU; Subkey: "{#StartupKey}"; ValueType: none; ValueName: "{#AppName}"; Flags: deletevalue; Tasks: not startup

[Run]
Filename: "{app}\{#AppExeName}"; Parameters: "--settings"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  StartupTaskInitialized: Boolean;

procedure CurPageChanged(CurPageID: Integer);
var
  I: Integer;
  Arg: String;
begin
  if (CurPageID <> wpSelectTasks) or StartupTaskInitialized then
    Exit;
  StartupTaskInitialized := True;
  if not RegKeyExists(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppId}_is1') then
    Exit;
  for I := 1 to ParamCount do
  begin
    Arg := Uppercase(ParamStr(I));
    if (Pos('/TASKS=', Arg) = 1) or (Pos('/MERGETASKS=', Arg) = 1) or (Pos('/LOADINF=', Arg) = 1) then
      Exit;
  end;
  if RegValueExists(HKCU, '{#StartupKey}', '{#AppName}') then
    WizardSelectTasks('startup')
  else
    WizardSelectTasks('!startup');
end;

function InitializeSetup: Boolean;
begin
  Result := IsDotNetInstalled(net48, 0);
  if not Result then
    SuppressibleMsgBox(FmtMessage(SetupMessage(msgWinVersionTooLowError), ['.NET Framework', '4.8']),
      mbCriticalError, MB_OK, IDOK);
end;
