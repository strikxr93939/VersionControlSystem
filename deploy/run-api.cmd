@echo off
cd /d "%~dp0..\backend\VersionControl.Api"
echo Starting VersionControl API on http://localhost:5186 ...
echo Swagger: http://localhost:5186/swagger
echo.
dotnet run --launch-profile http
pause
