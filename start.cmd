@echo off
rem Starts ProductivityApp from this folder, without installing it (Windows): double-click this file.
rem The first launch writes its log to %LOCALAPPDATA%\ProductivityApp\first-launch.txt
set "exe="
if exist "%~dp0publish\ProductivityApp.exe" set "exe=%~dp0publish\ProductivityApp.exe"
if not defined exe (
  echo Not found: publish\ProductivityApp.exe
  pause
  exit /b 1
)
rem A file downloaded with a browser is marked as such: Windows would stop it with a warning first.
powershell -NoProfile -NonInteractive -Command "Unblock-File -LiteralPath $env:exe" >nul 2>&1
start "" "%exe%"
