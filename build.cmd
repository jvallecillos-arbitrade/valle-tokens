@echo off
rem Compila ValleTokens.exe con el compilador de .NET Framework que ya trae Windows
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist bin mkdir bin
if not exist app.ico (
  "%FW%\csc.exe" /nologo /out:bin\MakeIcon.exe /r:System.Drawing.dll tools\MakeIcon.cs || exit /b 1
  bin\MakeIcon.exe app.ico || exit /b 1
)
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /nowarn:1690 ^
  /out:bin\ValleTokens.exe /win32icon:app.ico /win32manifest:app.manifest ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Xml.dll /r:System.Xaml.dll ^
  "/lib:%FW%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll ^
  src\*.cs || exit /b 1
echo OK: bin\ValleTokens.exe
