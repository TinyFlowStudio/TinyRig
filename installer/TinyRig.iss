; TinyRig Inno Setup 6 Installer Script
; Produces dist\TinyRig-Setup.exe

#define MyAppName "TinyRig"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "TinyRig Contributors"
#define MyAppURL "https://github.com/Tiny1223484840/TinyRig"
#define MyAppExeName "TinyRig.exe"
#define PublishDir "..\publish\TinyRig-win-x64"

[Setup]
AppId={{7E4B63A1-9F1C-4B8E-B5A2-2D8F1C9E4A01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=TinyRig-Setup
SetupIconFile=..\src\TinyRig.App\Assets\app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[CustomMessages]
english.TaskAutoStart=Start TinyRig with Windows (Task Scheduler, Highest Privileges)
english.TaskDesktopIcon=Create a desktop shortcut
english.TaskStartMenuIcon=Create a Start Menu shortcut
english.KeepConfigPrompt=Do you want to keep your TinyRig configuration and logs in %LOCALAPPDATA%\TinyRig?
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
chinesesimplified.TaskAutoStart=开机自动启动 TinyRig（任务计划程序 · 最高权限）
chinesesimplified.TaskDesktopIcon=创建桌面快捷方式
chinesesimplified.TaskStartMenuIcon=创建开始菜单快捷方式
chinesesimplified.KeepConfigPrompt=是否保留位于 %LOCALAPPDATA%\TinyRig 的配置文件与日志？
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startmenuicon"; Description: "{cm:TaskStartMenuIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: startmenuicon
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"; Tasks: startmenuicon
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "schtasks.exe"; Parameters: "/Create /F /TN ""{#MyAppName}"" /SC ONLOGON /RL HIGHEST /TR ""\""{app}\{#MyAppExeName}\"" --autostart"""; Flags: runhidden waituntilterminated; Tasks: autostart
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/F /IM {#MyAppExeName}"; Flags: runhidden waituntilterminated; RunOnceId: "KillTinyRig"
Filename: "schtasks.exe"; Parameters: "/Delete /F /TN ""{#MyAppName}"""; Flags: runhidden waituntilterminated; RunOnceId: "DeleteTinyRigTask"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ConfigDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    ConfigDir := ExpandConstant('{localappdata}\TinyRig');
    if DirExists(ConfigDir) and not UninstallSilent then
    begin
      if MsgBox(CustomMessage('KeepConfigPrompt'), mbConfirmation, MB_YESNO) = IDNO then
      begin
        DelTree(ConfigDir, True, True, True);
      end;
    end;
  end;
end;
