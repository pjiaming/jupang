#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef PayloadDir
  #error PayloadDir is required
#endif
#ifndef ResultDir
  #error ResultDir is required
#endif

[Setup]
AppId={{4BA932AE-04CB-4A97-B242-BA58EBB726B4}
AppName=句旁
AppVersion={#AppVersion}
AppVerName=句旁 {#AppVersion}
VersionInfoVersion={#AppVersion}.0
VersionInfoDescription=句旁安装程序
DefaultDirName={localappdata}\Programs\Jupang
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
OutputDir={#ResultDir}
OutputBaseFilename=Jupang-{#AppVersion}-Windows-x64-Setup
SetupIconFile=..\src\Jupang\Assets\Jupang.ico
UninstallDisplayIcon={app}\Jupang.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableWelcomePage=no
CloseApplications=no
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[LangOptions]
DialogFontName=Microsoft YaHei UI
WelcomeFontName=Microsoft YaHei UI

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："

[Files]
Source: "{#PayloadDir}\Jupang.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\Jupang.Ui.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\Jupang.Ui.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "ThirdPartyNotices.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\句旁"; Filename: "{app}\Jupang.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\句旁"; Filename: "{app}\Jupang.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Jupang.exe"; Description: "启动句旁"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

function StartupCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\Jupang.exe') + '" --startup';
end;

function AppIsRunning(): Boolean;
begin
  Result := FindWindowByClassName('JupangResident') <> 0;
end;

function InitializeSetup(): Boolean;
var
  Release: Cardinal;
begin
  Result := False;
  if AppIsRunning() then
  begin
    SuppressibleMsgBox('句旁正在运行。请先从托盘菜单选择“退出”，再重新打开安装程序。', mbInformation, MB_OK, IDOK);
    Exit;
  end;
  if not RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) or (Release < 528040) then
  begin
    SuppressibleMsgBox('需要 .NET Framework 4.8 或更新版本。请先通过 Windows 更新补齐系统组件，再安装句旁。', mbError, MB_OK, IDOK);
    Exit;
  end;
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if AppIsRunning() then
    Result := '句旁正在运行。请先保存需要的内容，并从托盘菜单选择“退出”，然后重试。';
end;

function InitializeUninstall(): Boolean;
begin
  Result := not AppIsRunning();
  if not Result then
    SuppressibleMsgBox('句旁正在运行。请先从托盘菜单选择“退出”，再卸载。已保存的模型设置和 Key 会保留。', mbInformation, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
begin
  if CurStep = ssPostInstall then
    if RegQueryStringValue(HKCU, RunKey, 'Jupang', Command) and (Command <> '') then
      if not RegWriteStringValue(HKCU, RunKey, 'Jupang', StartupCommand()) then
        SuppressibleMsgBox('安装已完成，但开机启动路径未能更新。请启动句旁，从托盘菜单重新设置“开机启动”。', mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, RunKey, 'Jupang', Command) and (CompareText(Command, StartupCommand()) = 0) then
      if not RegDeleteValue(HKCU, RunKey, 'Jupang') then
        SuppressibleMsgBox('程序已卸载，但开机启动项未能移除。请在 Windows 的“启动应用”中关闭句旁。', mbInformation, MB_OK, IDOK);
end;
