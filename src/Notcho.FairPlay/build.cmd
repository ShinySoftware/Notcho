@echo off
rem Builds notcho-fairplay.exe into %1 for %2 (arm64 or x64; default: this machine's) with Visual Studio's C compiler,
rem found by vswhere, as the Windows head's NativeAOT publish needs Visual Studio's C++ tools anyway.
setlocal
set "here=%~dp0"
set "out=%~1"
if "%out%"=="" set "out=%here%bin\notcho-fairplay.exe"
set "arch=%~2"
if "%arch%"=="" if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" (set "arch=arm64") else (set "arch=x64")
set "host=x64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "host=arm64"
set "vswhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.ARM64 Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs for /f "usebackq delims=" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs (
    echo notcho-fairplay: Visual Studio's C++ tools aren't installed. 1>&2
    exit /b 1
)
if /i "%host%"=="%arch%" (set "target=%arch%") else (set "target=%host%_%arch%")
call "%vs%\VC\Auxiliary\Build\vcvarsall.bat" %target% >nul || exit /b 1
for %%d in ("%out%") do if not exist "%%~dpd" mkdir "%%~dpd"
set "objs=%TEMP%\notcho-fairplay-%RANDOM%"
mkdir "%objs%"
cl /nologo /O2 /W0 /MT /Fo"%objs%\\" /Fe"%out%" "%here%main.c" "%here%playfair\playfair.c" "%here%playfair\omg_hax.c" "%here%playfair\modified_md5.c" "%here%playfair\sap_hash.c" "%here%playfair\hand_garble.c" >"%objs%\cl.log" || (type "%objs%\cl.log" & rmdir /s /q "%objs%" & exit /b 1)
rmdir /s /q "%objs%"