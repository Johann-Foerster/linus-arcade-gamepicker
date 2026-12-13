@echo off
setlocal
cd /d "%~dp0"
if not defined ARCADE_BIN set "ARCADE_BIN=bin\windows-x64"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%ARCADE_BIN%" mkdir "%ARCADE_BIN%" || exit /b 1
for %%A in (Picker Setup) do (
    "%CSC%" /nologo /codepage:65001 /optimize+ /target:winexe /out:"%ARCADE_BIN%\Arcade%%A.exe" /main:Arcade.%%A /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs || exit /b 1
)
copy /y README.md "%ARCADE_BIN%\" >nul || exit /b 1
copy /y LICENSE "%ARCADE_BIN%\" >nul || exit /b 1
echo Built applications in %ARCADE_BIN%
