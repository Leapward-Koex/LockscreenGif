@echo off
setlocal
if /i not "%USERNAME%"=="WDAGUtilityAccount" exit /b 2
if not exist C:\Input\RunUI.cmd exit /b 2
if not exist C:\Results\ exit /b 2
> C:\Results\startup.log echo Copying test app
robocopy.exe C:\Input C:\TestApp /E /R:1 /W:1 /NP /NFL /NDL >> C:\Results\startup.log
if errorlevel 8 goto fail
cd /d C:\TestApp
set "SCALE=%~1"
if "%SCALE%"=="" set "SCALE=100"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\TestApp\RunStandardUser.ps1 -Percent %SCALE% >> C:\Results\startup.log 2>&1
if errorlevel 1 goto fail
> C:\Results\finished.txt echo PASS
exit /b 0
:fail
wevtutil qe Application /c:4 /rd:true /f:text >> C:\Results\startup.log
> C:\Results\finished.txt echo FAIL
exit /b 1
