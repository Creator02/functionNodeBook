@echo off
setlocal
set "diagnosticPowerShell=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if exist "%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe" set "diagnosticPowerShell=%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
"%diagnosticPowerShell%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Collect-Win7Diagnostics.ps1"
if exist "%SystemRoot%\SysWOW64\WindowsPowerShell\v1.0\powershell.exe" "%SystemRoot%\SysWOW64\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0Collect-Win7Diagnostics.ps1"
echo.
echo Please send the diagnostic TXT files shown above.
pause
endlocal
