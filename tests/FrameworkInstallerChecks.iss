; Exercises the production prerequisite decisions without installing a runtime or changing services.
[Setup]
AppName=FileManagerTool Framework Checks
AppVersion=1.0
DefaultDirName={tmp}\FileManagerTool-FrameworkChecks
PrivilegesRequired=lowest
Uninstallable=no
CreateAppDir=no
OutputDir=..\artifacts\framework-check
OutputBaseFilename=FrameworkInstallerChecks

[Code]
#include "..\installer\Framework.iss"

var CheckCount: Integer;

procedure Check(Condition: Boolean; Name: String);
begin
  if not Condition then RaiseException('FAIL ' + Name);
  CheckCount := CheckCount + 1;
  Log('PASS ' + Name);
end;

function InitializeSetup: Boolean;
var Message, ResultPath: String;
begin
  Result := False;
  ResultPath := ExpandConstant('{param:RESULT}');
  try
    Check(FrameworkPreflightError(False, False) = '', 'Preflight_NormalMode_AllowsStoppedManualService');
    Check(Pos('安全模式', FrameworkPreflightError(True, False)) > 0, 'Preflight_SafeMode_ExplainsNormalBoot');
    Check(Pos('services.msc', FrameworkPreflightError(False, True)) > 0, 'Preflight_DisabledService_ExplainsRepair');
    Check(Pos('安全模式', FrameworkPreflightError(True, True)) > 0, 'Preflight_BothFailures_PrioritizesNormalBoot');
    Check(FrameworkInstallResult(0, True, 'test.html') = '', 'Install_SuccessAndDetected_AllowsApplication');
    Check(not FrameworkRestartRequired, 'Install_Success_DoesNotRequireRestart');
    Message := FrameworkInstallResult(0, False, 'test.html');
    Check(Pos('未检测到', Message) > 0, 'Install_ZeroWithoutFramework_BlocksApplication');
    Check(Pos('test.html', Message) > 0, 'Install_Failure_IncludesPersistentLog');
    Check(FrameworkInstallResult(3010, False, 'test.html') = '', 'Install_3010_AllowsFilesBeforeRestart');
    Check(FrameworkRestartRequired, 'Install_3010_RequiresRestart');
    Check(FrameworkInstallResult(1641, False, 'test.html') = '', 'Install_1641_AcceptsRestartInitiated');
    Check(FrameworkRestartRequired, 'Install_1641_RequiresRestart');
    Message := FrameworkInstallResult(1601, False, '中文路径\test.html');
    Check(Pos('无法访问 Windows Installer 服务', Message) > 0, 'Install_1601_IdentifiesServiceFailure');
    Check(Pos('services.msc', Message) > 0, 'Install_1601_ExplainsServiceRecovery');
    Check(Pos('中文路径\test.html', Message) > 0, 'Install_1601_PreservesLogPath');
    Check(not FrameworkRestartRequired, 'Install_Failure_ClearsRestartFlag');
    Check(Pos('错误码 1601', FrameworkInstallResult(-2147023295, False, 'test.html')) > 0, 'Install_HResult1601_IdentifiesServiceFailure');
    Check(Pos('另一个安装程序', FrameworkInstallResult(1618, False, 'test.html')) > 0, 'Install_1618_ExplainsConcurrentInstall');
    Check(Pos('SP1', FrameworkInstallResult(5100, False, 'test.html')) > 0, 'Install_5100_ExplainsSystemRequirements');
    Check(Pos('错误码 1234', FrameworkInstallResult(1234, False, 'test.html')) > 0, 'Install_UnknownFailure_PreservesExitCode');
    Check(FrameworkInstallResult(1601, True, 'test.html') <> '', 'Install_NonzeroWithFramework_DoesNotHideFailure');
    SaveStringToFile(ResultPath, 'PASS ' + IntToStr(CheckCount) + ' framework installer checks', False);
  except
    SaveStringToFile(ResultPath, GetExceptionMessage, False);
  end;
end;
