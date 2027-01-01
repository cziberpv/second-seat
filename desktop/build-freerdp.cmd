@echo off
rem Expects next to this file:
rem   freerdp\freerdp-<version>   sources with freerdp.patch applied
rem   freerdp\ssl                 OpenSSL and zlib: include, lib, bin
rem Installs into freerdp\dist, where build.cmd looks for it.
cd /d "%~dp0freerdp" || exit /b 1
for /d %%d in (freerdp-*) do set "src=%%d"
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "PATH=%vs%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin;%vs%\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja;%PATH%"
cmake -G Ninja -S "%src%" -B out -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX=%CD:\=/%/dist -DOPENSSL_ROOT_DIR=%CD:\=/%/ssl -DZLIB_ROOT=%CD:\=/%/ssl -DWITH_SERVER=OFF -DWITH_CLIENT_SDL=OFF -DWITH_FFMPEG=OFF -DWITH_SWSCALE=OFF -DWITH_JSON_DISABLED=ON -DWITH_URIPARSER=OFF -DCHANNEL_URBDRC=OFF -DWITH_MANPAGES=OFF -DBUILD_TESTING=OFF -DWITH_SAMPLE=ON -DWITH_WINPR_TOOLS=OFF || exit /b 2
ninja -C out install || exit /b 3
echo BUILT
