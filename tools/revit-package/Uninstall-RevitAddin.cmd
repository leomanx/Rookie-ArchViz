@echo off
setlocal
chcp 65001 >nul
echo ============================================================
echo   Rookie-ArchViz - Revit 2026 Add-in Uninstaller
echo ============================================================
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Uninstall-RevitAddin.ps1"
echo.
pause
