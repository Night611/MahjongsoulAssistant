@echo off
rem Build only when the executable is missing. Run Build.ps1 after source changes.
setlocal
if not exist "%~dp0MahjongAssistant.exe" (
    powershell.exe -NoProfile -File "%~dp0Build.ps1"
    if errorlevel 1 (
        pause
        exit /b 1
    )
)
start "" "%~dp0MahjongAssistant.exe"
