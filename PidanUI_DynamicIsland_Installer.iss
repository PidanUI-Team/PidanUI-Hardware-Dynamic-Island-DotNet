; PidanUI 硬件监控灵动岛 —— Inno Setup 安装包脚本。
; 版本由发布流水线从 AssemblyInfo.cs 提取后经 /DMyAppVersion=<版本> 注入，
; 本地直接编译时用下方占位值，仅用于验证脚本语法，不作为发布版本。
; 所有路径相对本脚本所在目录（仓库根目录），便于 CI 与本地一致。

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0-local"
#endif

#define MyAppName "PidanUI 硬件监控灵动岛"
#define MyAppPublisher "PidanUI Team"
#define MyAppURL "https://pidanui.eggycore.top"
#define MyAppExeName "PidanUI_DynamicIsland.exe"
#define PublishDir "DynamicIsland\bin\publish"
#define DoubleAmp(Value) StringChange(Value, "&", "&&")
#define EscapeConstArgument(Value) StringChange(StringChange(StringChange(Value, "%", "%25"), ",", "%2c"), "}", "%7d")

[Setup]
; AppId 与 DefaultDirName 是就地覆盖升级的根基，跨版本必须保持不变。
AppId={{F5C2E0D2-DBF1-4C09-889B-FDC233C12774}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={userpf}\PidanUI_DynamicIsland
UninstallDisplayIcon={app}\{#MyAppExeName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
PrivilegesRequired=lowest
; 升级时程序常驻托盘、占用自身文件：安装前自动关闭、装完自动重启，避免"文件被占用"中断升级。
; 静默升级调用方传 /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /FORCECLOSEAPPLICATIONS；
; 不传 /NORESTARTAPPLICATIONS 即会在装完后拉起程序（RestartApplications=yes 为默认行为）。
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
RestartApplications=yes
OutputDir=artifacts\installer
OutputBaseFilename=PidanUI_DynamicIsland_Installer_{#MyAppVersion}
SolidCompression=yes
WizardStyle=modern dynamic

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

; ==== 程序文件：随版本覆盖更新 ====
; config.json / Logs / carousel 均为用户数据，不在此列，升级与卸载都不会改动。
[Files]
Source: "{#PublishDir}\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\CommunityToolkit.Mvvm.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\Hardcodet.NotifyIcon.Wpf.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\Microsoft.Extensions.DependencyInjection.Abstractions.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\Microsoft.Extensions.DependencyInjection.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\MonitorModule.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\MonitorModule.pdb"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\PidanUI_DynamicIsland.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\PidanUI_DynamicIsland.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\PidanUI_DynamicIsland.pdb"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\PidanUI_DynamicIsland.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\Resources\*"; DestDir: "{app}\Resources"; Flags: ignoreversion recursesubdirs createallsubdirs
; NOTE: Don't use "Flags: ignoreversion" on any shared system files.

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#DoubleAmp(MyAppName)}}"; Flags: nowait postinstall skipifsilent
