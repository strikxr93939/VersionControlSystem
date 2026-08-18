@echo off
REM ============================================================
REM  TPO update / check script
REM  Called by VersionControl.Agent when an admin queues a task.
REM
REM  The agent runs:   cmd /c "update-tpo.bat <TaskType> <Arguments>"
REM    %1 = TaskType   -> "UpdateTPO" or "CheckTPO"
REM    %2 = Arguments  -> optional extra args from the admin panel
REM
REM  Everything you ECHO here is captured and shown in the
REM  admin panel ("TPO Tasks" tab -> Show output).
REM  The ERRORLEVEL you exit with becomes the task result:
REM    exit 0      -> task shown as "Completed"
REM    exit <> 0   -> task shown as "Failed"
REM ============================================================

setlocal
set TASK_TYPE=%1

echo [%DATE% %TIME%] TPO task started: %TASK_TYPE%

if /I "%TASK_TYPE%"=="CheckTPO" goto :check
goto :update

:check
echo Checking installed TPO version...
REM --- put your version-check commands here ---
REM example: query a registry key / read a file version
echo Check finished.
exit /b 0

:update
echo Installing latest TPO...
REM --- put your real update commands here, for example: ---
REM \\fileserver\tpo\setup.exe /silent /norestart
REM if %ERRORLEVEL% NEQ 0 ( echo Installer failed & exit /b %ERRORLEVEL% )
echo Update finished successfully.
exit /b 0
