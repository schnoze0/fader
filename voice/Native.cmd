@echo off
setlocal
cd /d "%~dp0.."
if not defined ORT_SDK set "ORT_SDK=%CD%\target\voice-sdk"
for /f "tokens=*" %%i in ('"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath') do set "VS=%%i"
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
if not exist "%ORT_SDK%\onnxruntime.lib" exit /b 1
copy /Y "%ORT_SDK%\onnxruntime*.dll" voice\pack\ >nul || exit /b 1
cl /nologo /EHsc /std:c++17 /O2 /MT /LD /I"%ORT_SDK%" /DPREPARE voice\neural.cpp /Fotarget\prepare.obj /Fe"%ORT_SDK%\prepare.dll" /link "%ORT_SDK%\onnxruntime.lib" /IMPLIB:target\prepare.lib
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++17 /O2 /MT /LD /I"%ORT_SDK%" voice\neural.cpp /Fotarget\neural.obj /Fevoice\pack\neural.dll /link "%ORT_SDK%\onnxruntime.lib" /IMPLIB:voice\neural.lib
