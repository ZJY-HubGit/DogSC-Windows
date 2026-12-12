@echo off
setlocal DisableDelayedExpansion
set "ps=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if exist "%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe" set "ps=%SystemRoot%\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules"
"%ps%" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Windows\Tools\Start-DogSC.ps1" %*
set "status=%errorlevel%"
if not "%status%"=="0" pause
exit /b %status%
