@echo off
rem Builds the kit with the VB compiler of .NET Framework 4.x (no Visual Studio needed) and runs the offline tests.
rem With Visual Studio: open AwalChat.ErpKit.sln instead.
setlocal
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\vbc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
set VBC="%FW%\vbc.exe" /nologo /codepage:65001 /optionstrict- /optioninfer+ /langversion:11
set REFS=/r:System.dll /r:System.Core.dll /r:System.Data.dll /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Xml.dll
if "%OUT%"=="" set OUT=%~dp0bin
if not exist "%OUT%" mkdir "%OUT%"

%VBC% /target:library /out:"%OUT%\AwalChat.ErpKit.Core.dll" %REFS% /imports:System "%~dp0src\AwalChat.ErpKit.Core\*.vb" || goto :error
%VBC% /target:winexe /out:"%OUT%\AwalChat.ErpKit.WinForms.exe" %REFS% /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Configuration.dll /r:"%OUT%\AwalChat.ErpKit.Core.dll" /imports:System,System.Windows.Forms,System.Drawing /main:AwalChat.ErpKit.WinForms.Startup "%~dp0src\AwalChat.ErpKit.WinForms\*.vb" || goto :error
%VBC% /target:exe /out:"%OUT%\AwalChat.ErpKit.Tests.exe" %REFS% /r:"%OUT%\AwalChat.ErpKit.Core.dll" /imports:System "%~dp0tests\AwalChat.ErpKit.Tests\*.vb" || goto :error

"%OUT%\AwalChat.ErpKit.Tests.exe" "%~dp0..\examples\template-types.json" || goto :error
echo.
echo Build and tests OK: %OUT%
exit /b 0

:error
echo.
echo FAILED
exit /b 1
