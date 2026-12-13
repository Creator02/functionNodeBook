@echo off
setlocal
rem Let Windows PowerShell initialize its own modules when called from PowerShell 7.
set "PSModulePath="
rem Resolve build.ps1 relative to this file, regardless of the working directory.
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\build.ps1" -Configuration Release -Test -Installer %*
exit /b %errorlevel%
