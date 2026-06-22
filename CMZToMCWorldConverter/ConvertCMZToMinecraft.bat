@echo off
setlocal

set "EXE=%~dp0CMZToMCWorldConverter.exe"
set "CONFIG=%~dp0config.json"

"%EXE%" "%CONFIG%"

echo.
pause
