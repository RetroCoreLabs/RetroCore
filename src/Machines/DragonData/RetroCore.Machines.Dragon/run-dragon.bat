@echo off
rem Launch a Dragon machine in GraphicsMachineRunner.
rem Usage: run-dragon.bat [32|64] [extra-args-forwarded-to-runner...]
rem Default variant is 32. Extra args pass through to the runner
rem (e.g. run-dragon.bat 32 --cart=adventure.rom, or --input=matrix).

setlocal

set VARIANT=%~1
if "%VARIANT%"=="" set VARIANT=32
if "%VARIANT%"=="32" goto ok
if "%VARIANT%"=="64" goto ok
echo Usage: run-dragon.bat [32^|64] [extra-args...]
echo.
echo   32  launch Dragon 32 ^(default^)
echo   64  launch Dragon 64
exit /b 1

:ok
shift

set DRAGON_DIR=%~dp0
set RUNNER_DIR=%DRAGON_DIR%..\Apps\GraphicsMachineRunner
set CONFIG=Debug
set DRAGON_DLL=%DRAGON_DIR%src\bin\%CONFIG%\net10.0\RetroCore.Machines.Dragon.dll
set MACHINE=Dragon%VARIANT%

echo [run-dragon] Building Machines.Dragon...
dotnet build "%DRAGON_DIR%src\RetroCore.Machines.Dragon.csproj" -c %CONFIG% --nologo -v minimal
if errorlevel 1 (
    echo [run-dragon] Build failed.
    exit /b 1
)

if not exist "%DRAGON_DLL%" (
    echo [run-dragon] ERROR: Dragon DLL not found at %DRAGON_DLL%
    exit /b 2
)

echo.
echo [run-dragon] Launching %MACHINE% via GraphicsMachineRunner ^(Shift+ESC to quit^)...
echo.

cd /d "%RUNNER_DIR%"
dotnet run --no-build -c %CONFIG% -- --dll "%DRAGON_DLL%" --machine %MACHINE% %*

endlocal
