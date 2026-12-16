@echo off
setlocal
if not exist "%~dp0MahjongAssistant.exe" (
    powershell.exe -NoProfile -File "%~dp0Build.ps1"
    if errorlevel 1 (
        pause
        exit /b 1
    )
)
start "" "%~dp0MahjongAssistant.exe"
