@echo off
setlocal
set "vswhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%vswhere%" exit /b 1
for /f "usebackq tokens=*" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vc=%%i\VC\Auxiliary\Build\vcvars64.bat"
if not exist "%vc%" exit /b 1
call "%vc%" >nul
if errorlevel 1 exit /b 1
cl /nologo /EHsc /O2 /LD Frames.cpp /link /out:frames.dll
