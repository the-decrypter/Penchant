; Installs for the current user only, so Windows never asks for an administrator.
; Settings live in %APPDATA%\Penchant. Setup and uninstall leave them alone.

#ifndef Version
  #define Version "0.0.0"
#endif

[Setup]
AppId={{6C0E4B0C-7C1B-4E0B-9B53-2C1F6E9A7D41}
AppName=Penchant
AppVersion={#Version}
AppPublisher=Penchant contributors
AppPublisherURL=https://github.com/the-decrypter/Penchant
AppSupportURL=https://github.com/the-decrypter/Penchant/issues
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\Penchant
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableFinishedPage=yes
AlwaysShowDirOnReadyPage=no
WizardStyle=modern dynamic
WizardSmallImageFile=..\assets\penchant.png
SetupIconFile=..\assets\penchant.ico
UninstallDisplayIcon={app}\Penchant.exe
UninstallDisplayName=Penchant
CloseApplications=no
OutputDir=..\build
OutputBaseFilename=Penchant-Setup
Compression=lzma2
SolidCompression=yes

[Messages]
SetupWindowTitle=Penchant
WizardReady=Install Penchant
ReadyLabel1=Penchant makes your drawing tablet work like a good mouse. It sits next to the clock and opens a short setup when this is done.
ReadyLabel2b=No driver, no restart, no administrator rights. If you've used Penchant before, your settings are kept.

[Files]
Source: "..\build\Penchant.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "License.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY.md"; DestDir: "{app}"; DestName: "Third-party notices.txt"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Penchant"; Filename: "{app}\Penchant.exe"

[Registry]
; the app adds this when "Start with Windows" is on
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Penchant"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\Penchant.exe"; Parameters: "{code:LaunchOptions}"; Flags: nowait

[UninstallRun]
Filename: "{app}\Penchant.exe"; Parameters: "--quit"; RunOnceId: "Quit"

[Code]
function LaunchOptions(Param: String): String;
begin
  if ExpandConstant('{param:update|0}') = '1' then Result := '--background' else Result := '--setup';
end;

procedure WaitUntilClosed;
var
  I: Integer;
begin
  for I := 1 to 40 do
    if CheckForMutexes('Penchant.Running') then Sleep(150) else Break;
  Sleep(200);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  if CheckForMutexes('Penchant.Running') then begin
    Exec(ExpandConstant('{app}\Penchant.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
    WaitUntilClosed;
    // If it hangs, don't leave a half-finished update behind.
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Penchant.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then WaitUntilClosed;
end;
