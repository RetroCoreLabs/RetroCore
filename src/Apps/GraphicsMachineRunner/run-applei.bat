@echo off
REM ─────────────────────────────────────────────────────────────────────
REM  Start the Apple I machine in the generic SDL2 graphics runner.
REM  ROM is embedded — no external file required.
REM ─────────────────────────────────────────────────────────────────────

setlocal

set "RUNNER=%~dp0bin\Debug\net10.0\graphicsmachinerun.exe"
set "APPLEI_DLL=%~dp0..\..\RetroCore.Machines.AppleI\src\bin\Debug\net10.0\RetroCore.Machines.AppleI.dll"

if not exist "%RUNNER%" (
    echo Runner not built. Building GraphicsMachineRunner...
    pushd "%~dp0"
    dotnet build -nologo
    popd
)

if not exist "%APPLEI_DLL%" (
    echo Apple I DLL not built. Building Machines.AppleI...
    pushd "%~dp0..\..\RetroCore.Machines.AppleI"
    dotnet build -nologo
    popd
)

"%RUNNER%" --dll "%APPLEI_DLL%" %*

endlocal
