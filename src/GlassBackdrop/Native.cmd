@echo off
setlocal
set "finder=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%v in (`"%finder%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%v"
if not defined vs exit /b 1
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
if not exist obj\native mkdir obj\native
cl /nologo /std:c++20 /EHsc /O2 /MT /permissive- /utf-8 /LD /Foobj\native\Backdrop.obj "%~dp0Backdrop.cpp" /link /OUT:obj\native\GlassBackdrop.dll /IMPLIB:obj\native\Backdrop.lib windowsapp.lib user32.lib dwmapi.lib gdi32.lib coremessaging.lib dxguid.lib
exit /b %errorlevel%
