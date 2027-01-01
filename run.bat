@echo off
cd /d "%~dp0"
set BINDIR=%~dp0build\UAlbion\bin\Release\net9.0

if x%1 == xextract goto extract
if x%1 == xbuild goto build

if exist "_neu\mods" call :neu                                                                           
set ARGS=%*
if "%ARGS%"=="" set ARGS=-d3d

rem Every start gets its own directory in "logs": console.txt = this window, game.txt = detailed report of the game.
for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyy-MM-dd_HH-mm-ss"') do set STAMP=%%i
set UALBION_SESSION_LOG=%~dp0logs\%STAMP%
mkdir "%UALBION_SESSION_LOG%"
powershell -NoProfile -Command "dotnet run -c Release --project src\ualbion -- %ARGS% 2>&1 | Tee-Object -FilePath $env:UALBION_SESSION_LOG\console.txt"
echo.
echo Logs: %UALBION_SESSION_LOG%
pause
goto end

:extract
dotnet run --project src\Tools\Exporter
pause
goto end

:build
dotnet build -c Release src\ualbion.full.sln
copy /Y %BINDIR%\native\win-x64\SDL2.dll %BINDIR%
copy /Y deps\veldrid-spirv\bin\Debug\libveldrid-spirv.dll %BINDIR%
pause
goto end

:end
goto :eof

rem Changed shaders wait in "_neu" until the game is started the next time, because a running game would load them at once.
:neu
echo Taking over new files from "_neu"...
xcopy /E /Y /I /Q "_neu\mods" "mods"
if errorlevel 1 goto :eof
rmdir /S /Q "_neu\mods"
goto :eof
