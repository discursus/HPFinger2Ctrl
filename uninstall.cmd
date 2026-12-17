@echo off
setlocal
cd /d "%~dp0"

set "INSTALL_DIR=%LOCALAPPDATA%\Programs\FingerCtrl"
set "DST=%INSTALL_DIR%\FingerCtrl.exe"
set "SRC1=%~dp0dist\FingerCtrl.exe"
set "SRC2=%~dp0FingerCtrl.exe"
set "RUN_KEY=HKCU\Software\Microsoft\Windows\CurrentVersion\Run"

echo === Uninstalling FingerCtrl ===
if exist "%DST%" "%DST%" --exit >nul 2>&1
if exist "%SRC1%" "%SRC1%" --exit >nul 2>&1
if exist "%SRC2%" "%SRC2%" --exit >nul 2>&1
ping -n 3 127.0.0.1 >nul

reg delete "%RUN_KEY%" /v "FingerCtrl" /f >nul 2>&1
if errorlevel 1 (
  echo Autostart entry was not present.
) else (
  echo Autostart entry removed.
)

if exist "%DST%" del /f /q "%DST%" >nul 2>&1
if exist "%INSTALL_DIR%" rmdir /s /q "%INSTALL_DIR%" >nul 2>&1
if exist "%INSTALL_DIR%" (
  echo WARNING: could not remove "%INSTALL_DIR%" - close FingerCtrl and run uninstall.cmd again.
) else (
  echo Program files removed from "%INSTALL_DIR%".
)

if /i "%~1"=="--purge" (
  if exist "%LOCALAPPDATA%\FingerCtrl" rmdir /s /q "%LOCALAPPDATA%\FingerCtrl"
  echo Settings and log removed.
) else (
  echo Settings and log are kept in "%LOCALAPPDATA%\FingerCtrl" ^(use "uninstall.cmd --purge" to remove^).
)
exit /b 0
