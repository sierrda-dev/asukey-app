@echo off
rem Double-clic : installe ou met a jour asukey (voir LISEZ-MOI.txt).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0fichiers\Install-asukey.ps1"
echo.
pause
