@echo off
setlocal
cd /d "%~dp0"
set "PS=%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\native\powershell\pwsh.exe"
if not exist "%PS%" set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
"%PS%" -NoProfile -File "%~dp0setup.ps1" -Action Uninstall
if errorlevel 1 (
    pause
    exit /b 1
)
