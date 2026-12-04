@echo off
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" -nologo -target:winexe -platform:x64 -optimize -win32manifest:app.manifest -win32icon:snow.ico -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -out:SnowDesk.exe Program.cs Native.cs OverlayWindow.cs SnowEngine.cs TrayController.cs SelfTest.cs
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
echo BUILD OK -^> SnowDesk.exe