@echo off
cd /d "%~dp0"
rem Startet das schon gebaute Spiel. Braucht nur eine .NET-Runtime (9 oder 10), kein SDK.
rem Baut nichts neu: nach Aenderungen am Quellcode run.bat benutzen (mit SDK).
set EXE=%~dp0build\UAlbion\bin\Release\net9.0\UAlbion.exe

set ARGS=%*
if "%ARGS%"=="" set ARGS=-d3d

for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyy-MM-dd_HH-mm-ss"') do set STAMP=%%i
set UALBION_SESSION_LOG=%~dp0logs\%STAMP%
mkdir "%UALBION_SESSION_LOG%"
powershell -NoProfile -Command "& $env:EXE %ARGS% 2>&1 | Tee-Object -FilePath $env:UALBION_SESSION_LOG\console.txt"
echo.
echo Logs: %UALBION_SESSION_LOG%
pause
