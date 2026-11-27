@echo off
cd /d "%~dp0"
if exist "bin\Design\CvTailor.Wpf.exe" (
    start "" "bin\Design\CvTailor.Wpf.exe"
) else if exist "bin\Release\net9.0-windows\CvTailor.Wpf.exe" (
    start "" "bin\Release\net9.0-windows\CvTailor.Wpf.exe"
) else (
    set "DOTNET_CLI_HOME=%~dp0.dotnet"
    dotnet run --project CvTailor.csproj --configuration Release
    if errorlevel 1 pause
)
