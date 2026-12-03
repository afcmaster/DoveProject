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
if not exist dist\obj mkdir dist\obj
rem Version: 0.3.N, where N is the build number: the commit count, or DOVE_BUILD when set.
set BASE=0.8
set BUILD=0
if defined DOVE_BUILD (set BUILD=%DOVE_BUILD%) else (for /f %%c in ('git rev-list --count HEAD 2^>nul') do set BUILD=%%c)
set VERSION=%BASE%.!BUILD!
> dist\obj\Version.cs echo using System.Reflection;
>> dist\obj\Version.cs echo [assembly: AssemblyVersion("!VERSION!.0")]
>> dist\obj\Version.cs echo [assembly: AssemblyFileVersion("!VERSION!.0")]
>> dist\obj\Version.cs echo [assembly: AssemblyInformationalVersion("!VERSION!")]
> dist\version.txt echo !VERSION!
set ICON=
if exist src\dove.ico set ICON=/win32icon:src\dove.ico
rem Embed every language pack from languages\ (English is built into the code).
set RES=
for %%f in (languages\*.lang) do set RES=!RES! /resource:%%f,lang.%%~nxf
rem Embed the terms of use (Help > Terms of use).
set RES=!RES! /resource:TERMS.md,TERMS.md
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /utf8output /codepage:65001 /out:dist\Dove.exe %ICON% %RES% /win32manifest:src\app.manifest /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Security.dll src\*.cs dist\obj\Version.cs
if errorlevel 1 exit /b 1
echo.
echo OK: dist\Dove.exe (version !VERSION!)
