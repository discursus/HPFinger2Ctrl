@echo off
setlocal
cd /d "%~dp0"

set "SRC=%~dp0dist\FingerCtrl.exe"
if not exist "%SRC%" if exist "%~dp0FingerCtrl.exe" set "SRC=%~dp0FingerCtrl.exe"

if not exist "%SRC%" (
  echo FingerCtrl.exe not found, building from source...
  call "%~dp0build.cmd"
  if errorlevel 1 exit /b 1
  set "SRC=%~dp0dist\FingerCtrl.exe"
)

if not exist "%SRC%" (
  echo ERROR: FingerCtrl.exe not found. Download the release archive or build from source with build.cmd.
  exit /b 1
)

set "INSTALL_DIR=%LOCALAPPDATA%\Programs\FingerCtrl"
set "DST=%INSTALL_DIR%\FingerCtrl.exe"
set "RUN_KEY=HKCU\Software\Microsoft\Windows\CurrentVersion\Run"

echo === Installing FingerCtrl ===
if exist "%DST%" (
  "%DST%" --exit >nul 2>&1
  ping -n 2 127.0.0.1 >nul
)

if not exist "%INSTALL_DIR%" mkdir "%INSTALL_DIR%"
copy /y "%SRC%" "%DST%" >nul
if errorlevel 1 (
  echo COPY FAILED: "%DST%" is probably still in use. Close FingerCtrl and retry.
  exit /b 1
)

reg add "%RUN_KEY%" /v "FingerCtrl" /t REG_SZ /d "\"%DST%\" --minimized" /f >nul
if errorlevel 1 (
  echo WARNING: failed to register autostart in HKCU Run.
) else (
  echo Autostart enabled: "%DST%" --minimized
)

start "" "%DST%" --minimized
echo.
echo OK: installed to "%DST%"
echo Tray icon should appear. Right-click it for modes / pause / exit.
echo Config and log: "%LOCALAPPDATA%\FingerCtrl"
exit /b 0
