@echo off
setlocal
cd /d "%~dp0"
if not defined ARCADE_BIN set "ARCADE_BIN=bin\windows-x64"
for %%A in (Picker Setup) do (
    dotnet publish projects\%%A\Arcade%%A.csproj -c Release --self-contained false -p:DebugType=none -o "%ARCADE_BIN%" || exit /b 1
)
copy /y "lib\HIDMaestro-*.txt" "%ARCADE_BIN%\" >nul || exit /b 1
copy /y README.md "%ARCADE_BIN%\" >nul || exit /b 1
copy /y LICENSE "%ARCADE_BIN%\" >nul || exit /b 1
dotnet publish projects\Controller\ArcadeController.csproj -c Release --self-contained false -p:DebugType=none -o bin\controller-service || exit /b 1
dotnet tool restore || exit /b 1
dotnet tool run wix -- build installer\Controller.wxs -arch x64 -bindpath bin\controller-service -bindpath lib -bindpath . -pdbtype none -intermediateFolder bin\wix -o "%ARCADE_BIN%\ArcadeController.msi" || exit /b 1
echo Built applications in %ARCADE_BIN%
