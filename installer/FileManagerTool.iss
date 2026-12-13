#ifndef AppVersion
  #define AppVersion "0.8.3"
#endif
#ifndef AppIdValue
  #define AppIdValue "{{A5AC970D-DDB7-4F09-B072-F4E34D00A6DC}"
#endif
#ifndef AppRegistryKey
  #define AppRegistryKey "Software\FileManagerTool"
#endif
#ifndef OutputBaseName
  #define OutputBaseName "FileManagerTool-" + AppVersion + "-Setup"
#endif
#ifndef DefaultInstallDirectory
  #define DefaultInstallDirectory "{localappdata}\Programs\FileManagerTool"
#endif
#ifndef AppGroupName
  #define AppGroupName "文件管理器"
#endif
#ifndef AppMutexName
  #define AppMutexName "Local\FileManagerTool.Desktop"
#endif
#define BuildDirectory "..\src\FileManagerTool\bin\Release"
#ifndef FrameworkInstaller
  #define FrameworkInstaller "..\artifacts\dependencies\ndp48-x86-x64-allos-enu.exe"
#endif

[Setup]
AppId={#AppIdValue}
AppName=文件管理器
AppVersion={#AppVersion}
AppPublisher=FileManagerTool
SetupIconFile=..\assets\FileManagerTool.ico
DefaultDirName={code:GetDefaultInstallDirectory}
DisableDirPage=no
UsePreviousAppDir=yes
ChangesEnvironment=yes
DisableProgramGroupPage=yes
DefaultGroupName={#AppGroupName}
PrivilegesRequired=lowest
MinVersion=6.1sp1
OutputDir=..\artifacts
OutputBaseFilename={#OutputBaseName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
UninstallDisplayIcon={app}\FileManagerTool.exe
SetupMutex=FileManagerTool.Setup
AppMutex={#AppMutexName}

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式"

[Files]
Source: "{#BuildDirectory}\FileManagerTool.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BuildDirectory}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BuildDirectory}\FileManagerTool.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#BuildDirectory}\x86\SQLite.Interop.dll"; DestDir: "{app}\x86"; Flags: ignoreversion
Source: "{#BuildDirectory}\x64\SQLite.Interop.dll"; DestDir: "{app}\x64"; Flags: ignoreversion
Source: "{#BuildDirectory}\x86\D3DCompiler_47.dll"; DestDir: "{app}\x86"; Flags: ignoreversion
Source: "{#BuildDirectory}\x64\D3DCompiler_47.dll"; DestDir: "{app}\x64"; Flags: ignoreversion
Source: "{#BuildDirectory}\x86\tesseract50.dll"; DestDir: "{app}\x86"; Flags: ignoreversion
Source: "{#BuildDirectory}\x86\leptonica-1.82.0.dll"; DestDir: "{app}\x86"; Flags: ignoreversion
Source: "{#BuildDirectory}\x64\tesseract50.dll"; DestDir: "{app}\x64"; Flags: ignoreversion
Source: "{#BuildDirectory}\x64\leptonica-1.82.0.dll"; DestDir: "{app}\x64"; Flags: ignoreversion
Source: "{#BuildDirectory}\tessdata\*.traineddata"; DestDir: "{app}\tessdata"; Flags: ignoreversion
Source: "..\docs\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\licenses\*.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#FrameworkInstaller}"; DestName: "ndp48.exe"; Flags: dontcopy nocompression

[Dirs]
Name: "{app}\data"; Flags: uninsneveruninstall

[Icons]
Name: "{group}\文件管理器"; Filename: "{app}\FileManagerTool.exe"
Name: "{group}\卸载文件管理器"; Filename: "{uninstallexe}"
Name: "{autodesktop}\文件管理器"; Filename: "{app}\FileManagerTool.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FileManagerTool.exe"; Description: "启动文件管理器"; Flags: nowait postinstall skipifsilent; Check: CanLaunchApplication

[UninstallDelete]
Type: filesandordirs; Name: "{app}\cache"
Type: filesandordirs; Name: "{app}\state"

[Code]
#include "InstallLocation.iss"
#include "Framework.iss"

function NeedRestart: Boolean;
begin
  Result := FrameworkRestartRequired;
end;

function CanLaunchApplication: Boolean;
begin
  Result := not FrameworkRestartRequired and HasFramework;
end;

procedure InitializeWizard;
var PreviousDirectory: String;
begin
  WizardForm.SelectDirLabel.Caption := '请选择安装目录。应用会在此目录保存 data 文件、标签数据库及配置，请选择当前用户可写入的位置。';
  PreviousDirectory := PreviousInstallDirectory;
  if PreviousDirectory <> '' then begin
    WizardForm.SelectDirLabel.Caption := '上次安装目录：' + PreviousDirectory + #13#10 + '更新时建议使用此目录，以继续使用已有分组和标签。';
    Log('Previous installation directory: ' + PreviousDirectory);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then SaveInstallLocationAndPath;
end;

function InitializeUninstall: Boolean;
begin
  if UninstallSilent then begin
    Log('Removing application state, unsaved drafts, tags and group records. Preserving original files and all data directory contents.');
    Result := True;
    exit;
  end;
  Result := MsgBox('卸载将删除程序、缓存、配置、未保存草稿、标签数据库和分组记录。磁盘原文件及 data 文件夹中的文档、导入副本、截图会保留。请先保存草稿并备份需要的标签和分组记录。是否继续？', mbConfirmation, MB_YESNO) = IDYES;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then RemoveInstallLocationAndPath;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    MsgBox('卸载已完成。用户文件保留在原位置。工具内保存的文件位于 ' + ExpandConstant('{app}\data') + '。', mbInformation, MB_OK);
end;
