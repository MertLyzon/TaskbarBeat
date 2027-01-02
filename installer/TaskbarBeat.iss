#ifndef AppVersion
  #define AppVersion "3.1.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish\TaskbarBeat-win-x64-self-contained"
#endif

#ifndef OutputDir
  #define OutputDir "..\publish\release"
#endif

[Setup]
AppId={{7E8E9D12-5B24-4D88-9C61-4A1E2F3B9011}
AppName=TaskbarBeat
AppVersion={#AppVersion}
AppVerName=TaskbarBeat {#AppVersion}
AppPublisher=MertLyzon
AppPublisherURL=https://github.com/MertLyzon/TaskbarBeat
AppSupportURL=https://github.com/MertLyzon/TaskbarBeat/issues
AppUpdatesURL=https://github.com/MertLyzon/TaskbarBeat/releases
DefaultDirName={autopf}\TaskbarBeat
DefaultGroupName=TaskbarBeat
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=TaskbarBeat-Setup-{#AppVersion}
SetupIconFile=..\src\TaskbarBeat\Assets\app.ico
UninstallDisplayIcon={app}\TaskbarBeat.exe
UninstallDisplayName=TaskbarBeat
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
turkish.LaunchAfterInstall=TaskbarBeat'i şimdi başlat
english.LaunchAfterInstall=Launch TaskbarBeat now
turkish.AutoStartTask=Windows açıldığında otomatik başlat
english.AutoStartTask=Start TaskbarBeat automatically with Windows
turkish.DesktopIconTask=Masaüstü kısayolu oluştur
english.DesktopIconTask=Create a desktop shortcut

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\TaskbarBeat"; Filename: "{app}\TaskbarBeat.exe"
Name: "{group}\{cm:UninstallProgram,TaskbarBeat}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\TaskbarBeat"; Filename: "{app}\TaskbarBeat.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TaskbarBeat"; ValueData: """{app}\TaskbarBeat.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\TaskbarBeat.exe"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\TaskbarBeat.exe"; Flags: nowait skipifnotsilent; Check: HasAutoRestartParam

[Code]
function HasAutoRestartParam(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), '/AUTORESTART') = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM TaskbarBeat.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopRunningApp();
  end;
end;
