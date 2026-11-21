var FrameworkRestartRequired: Boolean;

function FrameworkGetSystemMetrics(Index: Integer): Integer;
  external 'GetSystemMetrics@user32.dll stdcall';

function HasFramework: Boolean;
var Release: Cardinal;
begin
  Result := False;
  if RegQueryDWordValue(HKLM32, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) then
    Result := Release >= 528040;
  if not Result and IsWin64 then
    if RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) then
      Result := Release >= 528040;
end;

function FrameworkPreflightError(SafeMode, InstallerDisabled: Boolean): String;
begin
  Result := '';
  if SafeMode then
    Result := '当前 Windows 处于安全模式，无法安装 .NET Framework 4.8。请重启进入正常模式后重新运行安装包。'
  else if InstallerDisabled then
    Result := 'Windows Installer 服务已被禁用，无法安装 .NET Framework 4.8（可能导致错误码 1601）。请打开 services.msc，将 Windows Installer 的启动类型设为“手动”，启动服务后重试；受管理电脑请联系管理员。';
end;

function FrameworkInstallResult(ExitCode: Integer; FrameworkPresent: Boolean; LogPath: String): String;
begin
  Result := '';
  FrameworkRestartRequired := (ExitCode = 3010) or (ExitCode = 1641);
  if FrameworkRestartRequired then begin
    Log('.NET installation completed and requires a restart.');
    exit;
  end;
  if (ExitCode = 0) and FrameworkPresent then exit;

  if (ExitCode = 1601) or (ExitCode = -2147023295) then
    Result := '.NET Framework 4.8 安装失败（错误码 1601：无法访问 Windows Installer 服务）。' + #13#10 +
      '请先重启电脑并进入正常模式（非安全模式），再打开 services.msc，确认 Windows Installer 未被禁用并能启动，然后重试。若服务无法启动，请联系系统管理员修复 Windows Installer。'
  else if ExitCode = 1618 then
    Result := '另一个安装程序正在运行（错误码 1618）。请等待其他安装或 Windows 更新完成，必要时重启电脑，再重试。'
  else if ExitCode = 5100 then
    Result := '当前系统不满足 .NET Framework 4.8 的安装要求（错误码 5100）。请检查 Windows 版本及所需系统更新；Windows 7 必须为 SP1 并补齐所需更新。'
  else if ExitCode = 0 then
    Result := '.NET 安装程序已退出，但未检测到 .NET Framework 4.8。请查看日志确认安装状态，必要时重启后重试。'
  else
    Result := '.NET Framework 4.8 安装未完成，错误码 ' + IntToStr(ExitCode) + '。请检查 Windows 系统补丁及安装日志。';
  Result := Result + #13#10 + '安装日志：' + LogPath;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var ExitCode: Integer; ServiceStart: Cardinal; InstallerDisabled: Boolean;
    LogDirectory, LogPath: String;
begin
  Result := '';
  FrameworkRestartRequired := False;
  if HasFramework then begin
    Log('.NET Framework 4.8 or newer is present. Skipping bundled runtime installation.');
    exit;
  end;
  InstallerDisabled := False;
  if RegQueryDWordValue(HKLM, 'SYSTEM\CurrentControlSet\Services\msiserver', 'Start', ServiceStart) then
    InstallerDisabled := ServiceStart = 4;
  Result := FrameworkPreflightError(FrameworkGetSystemMetrics(67) <> 0, InstallerDisabled);
  if Result <> '' then begin
    Log(Result);
    exit;
  end;

  LogDirectory := ExpandConstant('{localappdata}\FileManagerTool\InstallerLogs');
  if not ForceDirectories(LogDirectory) then begin
    Result := '无法创建 .NET 安装日志目录：' + LogDirectory + '。请检查目录写入权限后重试。';
    exit;
  end;
  LogPath := AddBackslash(LogDirectory) + 'dotnet48-' + GetDateTimeString('yyyymmdd-hhnnss', '-', ':') + '.html';
  ExtractTemporaryFile('ndp48.exe');
  WizardForm.StatusLabel.Caption := '正在安装 .NET Framework 4.8，请稍候…';
  Log('Installing bundled .NET Framework 4.8. Administrator approval may be required. Log: ' + LogPath);
  if not ShellExec('runas', ExpandConstant('{tmp}\ndp48.exe'), '/q /norestart /log "' + LogPath + '"', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then begin
    Log('Could not launch .NET installer. Windows error: ' + IntToStr(ExitCode));
    if ExitCode = 1223 then
      Result := '已取消 Windows 管理员授权，.NET Framework 4.8 尚未安装。请重新运行安装包并允许授权。'
    else
      Result := '无法启动 .NET Framework 4.8 安装程序，Windows 错误码 ' + IntToStr(ExitCode) + '：' + SysErrorMessage(ExitCode);
  end else begin
    Log('.NET installer exit code: ' + IntToStr(ExitCode));
    Result := FrameworkInstallResult(ExitCode, HasFramework, LogPath);
  end;
  if Result <> '' then Log(Result);
end;
