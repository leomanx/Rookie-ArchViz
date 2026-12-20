@echo off
setlocal
chcp 65001 >nul
echo ============================================================
echo   Rookie-ArchViz - Revit 2026 Add-in Installer (Per-User)
echo ============================================================
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-RevitAddin.ps1"
echo.
pause
