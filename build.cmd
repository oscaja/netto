@echo off
rem Compila Netto con el compilador de C# incluido en Windows. Uso: build.cmd [test]
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" echo No se encuentra csc.exe de .NET Framework 4. & exit /b 1
if not exist dist mkdir dist
set "OPTS=/nologo /optimize+ /warn:4 /warnaserror+ /codepage:65001 /r:System.ServiceProcess.dll /r:Microsoft.CSharp.dll /r:System.Management.dll /r:System.Web.Extensions.dll"

if /i "%~1"=="test" goto test

"%FW%\csc.exe" %OPTS% /target:winexe /out:dist\Netto.exe /win32manifest:src\app.manifest /win32icon:assets\netto.ico ^
  /resource:src\MainWindow.xaml,MainWindow.xaml /resource:assets\fabricantes.gz,fabricantes.gz ^
  /r:"%FW%\WPF\PresentationFramework.dll" /r:"%FW%\WPF\PresentationCore.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:System.Xaml.dll /r:System.Windows.Forms.dll ^
  src\App.cs src\Pages.cs src\InstallPage.cs src\SystemPages.cs src\ToolPages.cs src\HealthPages.cs src\TransferPages.cs src\HistoryPage.cs src\HomePages.cs src\Theme.cs src\SelfUpdatePage.cs src\SelfUpdate.cs src\ExtrasPage.cs src\WindowsExtras.cs src\WifiPage.cs src\Wifi.cs src\NetworkPages.cs src\Devices.cs src\Stability.cs src\NetworkSpeed.cs src\Extras.cs src\Transfer.cs src\Health.cs src\WindowsUpdates.cs src\Core.cs src\Tools.cs src\Updates.cs src\Apps.cs src\SystemTools.cs src\RegistryCleaner.cs src\Catalog.cs src\AssemblyInfo.cs || exit /b 1
echo Creado dist\Netto.exe
exit /b 0

:test
"%FW%\csc.exe" %OPTS% /target:exe /out:dist\Tests.exe tests\Tests.cs src\Theme.cs src\SelfUpdate.cs src\WindowsExtras.cs src\Wifi.cs src\Devices.cs src\Stability.cs src\NetworkSpeed.cs src\Extras.cs src\Transfer.cs src\Health.cs src\WindowsUpdates.cs src\Core.cs src\Tools.cs src\Updates.cs src\Apps.cs src\SystemTools.cs src\RegistryCleaner.cs src\Catalog.cs || exit /b 1
dist\Tests.exe
exit /b %ERRORLEVEL%
