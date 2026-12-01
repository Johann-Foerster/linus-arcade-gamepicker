@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not defined ARCADE_BIN set "ARCADE_BIN=bin"
if not exist "%ARCADE_BIN%" mkdir "%ARCADE_BIN%"
copy /y "lib\Nefarius.ViGEm.Client.dll" "%ARCADE_BIN%\" >nul || exit /b 1
set "FACADE=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\netstandard.dll"
"%CSC%" /nologo /optimize+ /target:winexe /r:"%FACADE%" /r:lib\Nefarius.ViGEm.Client.dll /out:"%ARCADE_BIN%\ArcadePicker.exe" /main:Arcade.Picker /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs || exit /b 1
"%CSC%" /nologo /optimize+ /target:winexe /r:"%FACADE%" /r:lib\Nefarius.ViGEm.Client.dll /out:"%ARCADE_BIN%\ArcadeSetup.exe" /main:Arcade.Setup /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs || exit /b 1
echo Built applications in %ARCADE_BIN%
