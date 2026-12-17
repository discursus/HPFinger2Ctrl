@echo off
setlocal
cd /d "%~dp0"

echo === Building FingerCtrl (Release, net48, x64) ===
dotnet build "src\FingerCtrl\FingerCtrl.csproj" -c Release -p:Platform=x64 --nologo
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)

if not exist "dist" mkdir "dist"
copy /y "src\FingerCtrl\bin\x64\Release\net48\FingerCtrl.exe" "dist\FingerCtrl.exe" >nul
if errorlevel 1 (
  echo COPY FAILED
  exit /b 1
)
echo OK: dist\FingerCtrl.exe
exit /b 0
