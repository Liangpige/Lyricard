@echo off
rem Double-click this file. It asks for elevation once (needed to switch Windows
rem Sandbox on the first time), then runs the acceptance and keeps the window open.
rem Nothing is sent anywhere; results land in dist\sandbox\result.txt.

if /i "%~1"=="elev" goto run

powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -ArgumentList 'elev' -Verb RunAs"
exit /b

:run
cd /d "%~dp0..\.."
echo.
echo   Lyricard clean-machine acceptance
echo   project: %CD%
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "tools\sandbox\run.ps1" -Enable
echo.
echo   Done. The window stays open so you can read the summary above.
pause
