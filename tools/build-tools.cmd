@echo off
setlocal
cd /d "%~dp0"

echo === Building dev tools (KeySpy) ===
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /optimize+ /target:exe /out:"tools\KeySpy.exe" "tools\KeySpy.cs"
if errorlevel 1 exit /b 1
echo OK: tools\KeySpy.exe
exit /b 0
