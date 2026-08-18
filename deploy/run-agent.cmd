@echo off
cd /d "%~dp0..\agent\versioncontrol.agent"
echo Starting VersionControl Agent ...
echo API target: see appsettings.json -> Api:BaseUrl
echo.
dotnet run
pause
