@echo off
rem Builds MoonAccessStart.dll (32 bit) into this folder. Needs the Visual Studio 2022 build tools.
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvarsall.bat" x86 >nul
cd /d "%~dp0"
cl /nologo /O2 /MT /W3 /D_CRT_SECURE_NO_WARNINGS /LD xpstart.c /Fe:MoonAccessStart.dll /link /DEF:xpstart.def /OPT:REF user32.lib
del xpstart.obj MoonAccessStart.exp MoonAccessStart.lib 2>nul
