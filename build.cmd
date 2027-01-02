@echo off
setlocal
cd /d "%~dp0src"
set csc=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set wpf=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF
set opt=/nologo /nowarn:0649 /utf8output /codepage:65001 /platform:x64 /target:winexe /win32icon:seat.ico /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll /r:System.Security.dll
set seat=Version.cs SeatTray.cs SeatService.cs SeatNames.cs SeatLink.cs SeatSwitch.cs SeatInput.cs SeatDoor.cs SeatPause.cs SeatReport.cs Session.cs HidDevice.cs SeatPads.cs Lang.cs
set lang=
for %%f in (lang\*.txt) do call set lang=%%lang%% /resource:%%f,%%~nxf
set setup=%opt% /main:Setup /r:System.IO.Compression.dll /r:System.DirectoryServices.AccountManagement.dll /r:%wpf%\PresentationFramework.dll /r:%wpf%\PresentationCore.dll /r:%wpf%\WindowsBase.dll /r:%wpf%\UIAutomationProvider.dll /r:System.Xaml.dll %lang% SeatSetup.cs SeatWindow.cs Hardware.cs Sound.cs %seat%
if "%1"=="setup" goto setup
if not exist ..\dist mkdir ..\dist
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
for /f tokens^=2^ delims^=^" %%v in ('findstr AssemblyVersion Version.cs') do set version=%%v
rc /nologo /d VERSION=%version:.=,% /d VERSION_TEXT=\"%version%\" /fo %TEMP%\version.res version.rc || exit /b 1
cl /nologo /D_CRT_SECURE_NO_WARNINGS /W4 /EHsc /std:c++17 /O2 /MT /utf-8 /Fo%TEMP%\ /Fe..\dist\seatview.exe seatview.cpp seatscreens.cpp seatsound.cpp %TEMP%\version.res windowsapp.lib ole32.lib avrt.lib user32.lib gdi32.lib dxgi.lib d3d11.lib dxguid.lib winmm.lib advapi32.lib d3dcompiler.lib shlwapi.lib dwmapi.lib cfgmgr32.lib /link /SUBSYSTEM:WINDOWS /ENTRY:wmainCRTStartup || exit /b 1
set rdp=%~dp0freerdp
cl /nologo /LD /D_CRT_SECURE_NO_WARNINGS /W3 /wd4081 /EHsc /std:c++17 /O2 /MD /utf-8 /I"%rdp%\dist\include\freerdp3" /I"%rdp%\dist\include\winpr3" /I"%rdp%\ssl\include" /Fo%TEMP%\ /Fe..\dist\seatlink.dll seatlink.cpp seatmic.cpp %TEMP%\version.res /link /IMPLIB:%TEMP%\seatlink.lib /LIBPATH:"%rdp%\dist\lib" freerdp3.lib winpr3.lib freerdp-client3.lib winmm.lib ole32.lib avrt.lib shlwapi.lib windowsapp.lib || exit /b 1
copy /y "%rdp%\dist\bin\*.dll" ..\dist >nul & copy /y "%rdp%\ssl\bin\*.dll" ..\dist >nul
cl /nologo /D_CRT_SECURE_NO_WARNINGS /EHsc /std:c++17 /O2 /MT /utf-8 /Fo%TEMP%\ /Fe..\dist\seateye.exe seateye.cpp %TEMP%\version.res user32.lib gdi32.lib dwmapi.lib winmm.lib /link /SUBSYSTEM:WINDOWS /ENTRY:mainCRTStartup || exit /b 1
%csc% %opt% /out:..\dist\Seat.exe %lang% %seat% || exit /b 1
copy /y ..\THIRD-PARTY.txt ..\dist >nul
%csc% /out:..\dist\Setup.exe /win32manifest:settings.manifest %setup% || exit /b 1
:setup
%WINDIR%\System32\tar.exe -a -cf %TEMP%\seat-dist.zip -C ..\dist . || exit /b 1
%csc% /out:..\SecondSeatSetup.exe /win32manifest:setup.manifest /resource:%TEMP%\seat-dist.zip,dist %setup% || exit /b 1
echo BUILT
