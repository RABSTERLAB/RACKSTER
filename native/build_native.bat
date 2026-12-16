@echo off
setlocal
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1
if errorlevel 1 (
  echo Visual Studio build environment not found.
  exit /b 1
)
if not exist bin mkdir bin
cl /nologo /LD /O2 /W3 /D_CRT_SECURE_NO_WARNINGS rackster_dram.c /link /OUT:bin\rackster_dram.dll advapi32.lib ntdll.lib
if errorlevel 1 exit /b 1
echo Built native\bin\rackster_dram.dll
