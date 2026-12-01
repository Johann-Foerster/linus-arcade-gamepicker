@echo off
setlocal
cd /d "%~dp0.."
call build.cmd || exit /b 1
dotnet run --project tests\Checks.csproj -c Release
