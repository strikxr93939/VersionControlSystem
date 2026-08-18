@echo off
cd /d "%~dp0..\admin-client"
echo Installing dependencies...
call npm install
if %ERRORLEVEL% NEQ 0 (
    echo npm install failed. Try: npm install --legacy-peer-deps
    pause
    exit /b 1
)
echo.
echo Starting Admin Panel on http://localhost:3000 ...
echo Swagger API docs: http://localhost:5186/swagger
echo.
call npm start
pause
