@echo off
rem Builds Dove with the C# compiler that ships with Windows (.NET Framework 4.x).
rem No Visual Studio, SDK or package needed.
setlocal EnableDelayedExpansion
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo C# compiler not found. Install or enable .NET Framework 4.5 or newer.
  exit /b 1
)
if not exist dist mkdir dist
set ICON=
if exist src\dove.ico set ICON=/win32icon:src\dove.ico
rem Embed every language pack from languages\ (English is built into the code).
set RES=
for %%f in (languages\*.lang) do set RES=!RES! /resource:%%f,lang.%%~nxf
rem Embed the terms of use (Help > Terms of use).
set RES=!RES! /resource:TERMS.md,TERMS.md
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /utf8output /codepage:65001 /out:dist\Dove.exe %ICON% %RES% /win32manifest:src\app.manifest /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Xml.Linq.dll src\*.cs
if errorlevel 1 exit /b 1
echo.
echo OK: dist\Dove.exe
