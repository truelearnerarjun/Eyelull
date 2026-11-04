@echo off
rem Uses the C# compiler that ships with Windows, so no SDK is needed.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OPTS=/nologo /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll
if exist assets\eyelull.ico goto build
rem First build: compile once so the app can draw its own icon file.
if not exist assets mkdir assets
"%CSC%" %OPTS% /out:Eyelull.exe src\*.cs || exit /b 1
start /wait "" "%~dp0Eyelull.exe" --write-icon "%~dp0assets\eyelull.ico"
:build
"%CSC%" %OPTS% /win32icon:assets\eyelull.ico /out:Eyelull.exe src\*.cs
