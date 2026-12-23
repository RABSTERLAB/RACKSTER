@echo off
setlocal
rem Find an installed MSVC x64 toolchain (Community, Professional, or Build Tools).
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" (
  echo Visual Studio Installer vswhere.exe not found. Install Visual Studio C++ Build Tools.
  exit /b 1
)
set "VSROOT="
for /f "usebackq delims=" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%I"
if not defined VSROOT (
  echo Visual Studio x64 C++ Build Tools not found.
  exit /b 1
)
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
pushd "%~dp0"
if not exist bin mkdir bin
cl /nologo /LD /O2 /W3 /MT /D_CRT_SECURE_NO_WARNINGS /Fo:bin\rackster_dram.obj rackster_dram.c /link /OUT:bin\rackster_dram.dll /IMPLIB:bin\rackster_dram.lib advapi32.lib ntdll.lib
set "RESULT=%ERRORLEVEL%"
popd
if not "%RESULT%"=="0" exit /b %RESULT%
echo Built native\bin\rackster_dram.dll
