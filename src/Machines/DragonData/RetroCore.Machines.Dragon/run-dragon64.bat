@echo off
rem Launch Dragon 64 in GraphicsMachineRunner (SDL2 window, keyboard, audio).
rem Forwards any extra args to the runner (e.g. --cart=file.rom, --tape=file.cas, --input=matrix).

setlocal

set DRAGON_DIR=%~dp0
set RUNNER_DIR=%DRAGON_DIR%..\Apps\GraphicsMachineRunner
set CONFIG=Debug

rem Resolve built DLL path.
set DRAGON_DLL=%DRAGON_DIR%src\bin\%CONFIG%\net10.0\RetroCore.Machines.Dragon.dll

echo [run-dragon64] Building Dragon machine assembly...
dotnet build "%DRAGON_DIR%src\RetroCore.Machines.Dragon.csproj" -c %CONFIG% --nologo -v minimal
if errorlevel 1 (
    echo [run-dragon64] Build failed.
    exit /b 1
)

if not exist "%DRAGON_DLL%" (
    echo [run-dragon64] ERROR: Dragon DLL not found at %DRAGON_DLL%
    exit /b 2
)

echo.
echo [run-dragon64] Launching Dragon 64 via GraphicsMachineRunner...
echo [run-dragon64] Shift+ESC to quit.
echo.

cd /d "%RUNNER_DIR%"
dotnet run --no-build -c %CONFIG% -- --dll "%DRAGON_DLL%" --machine Dragon64 %*

endlocal
