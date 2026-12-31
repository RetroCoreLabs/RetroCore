@echo off
REM ─────────────────────────────────────────────────────────────────────
REM  Start an Apple II in the generic SDL3 graphics runner.
REM
REM  With no args it is an Apple ][+. The machine finds its ROM in the
REM  user's Documents\RetroCore\Machines\AppleII\ROMs\ directory.
REM
REM  The ROMs folder is resolved by querying the AppleII machine DLL via
REM     machinerun --dll AppleII.dll --print-path home
REM  (single source of truth: RetroCorePaths -- this tool gives it no folders,
REM  so it uses the platform folder: Windows Documents incl. OneDrive
REM  redirection, macOS / Linux conventions; it does not read the pointer file).
REM
REM  Pass --rom=<path> to force a specific ROM.
REM
REM  Examples:
REM    run-appleii.bat
REM    run-appleii.bat --rom=C:\ROMS\APPLE2E.ROM
REM    run-appleii.bat --rom=C:\ROMS\apple.rom
REM
REM  An Apple //e with APPLE2E.ROM:
REM    run-appleii.bat iie
REM ─────────────────────────────────────────────────────────────────────

setlocal

set "RUNNER=%~dp0bin\Debug\net10.0\graphicsmachinerun.exe"
set "APPLEII_DLL=%~dp0..\..\RetroCore.Machines.AppleII\src\bin\Debug\net10.0\RetroCore.Machines.AppleII.dll"
set "MACHINERUN=%~dp0..\MachineRunner\bin\Debug\net10.0\machinerun.exe"

if not exist "%RUNNER%" (
    echo Runner not built. Building GraphicsMachineRunner...
    pushd "%~dp0"
    dotnet build -nologo
    popd
)

if not exist "%APPLEII_DLL%" (
    echo Apple II DLL not built. Building Machines.AppleII...
    pushd "%~dp0..\..\RetroCore.Machines.AppleII"
    dotnet build -nologo
    popd
)

if not exist "%MACHINERUN%" (
    echo MachineRunner not built. Building it for --print-path queries...
    pushd "%~dp0..\MachineRunner"
    dotnet build -nologo
    popd
)

REM Resolve the canonical AppleII home folder, then append \ROMs\<rom>.
REM Capturing via temp file avoids cmd `for /f` nested-quote breakage when
REM either the runner or the DLL path contains spaces.
set "TMP_PATH=%TEMP%\run-appleii-path.txt"
"%MACHINERUN%" --dll "%APPLEII_DLL%" --print-path home > "%TMP_PATH%"
if errorlevel 1 (
    echo Failed to resolve AppleII home folder via --print-path.
    if exist "%TMP_PATH%" del "%TMP_PATH%"
    exit /b 2
)
set /p APPLEII_HOME=<"%TMP_PATH%"
del "%TMP_PATH%"
if not defined APPLEII_HOME (
    echo --print-path returned an empty path.
    exit /b 2
)
set "DEFAULT_IIE=%APPLEII_HOME%\ROMs\APPLE2E.ROM"
set "DEFAULT_IIPLUS=%APPLEII_HOME%\ROMs\apple.rom"

REM Accept "iie" / "ii+" shortcuts — the machine, and --rom= with the default path.
set "ARGS=%*"
set "MACHINE=AppleIIPlusMachine"
if /I "%~1"=="iie"  set "MACHINE=AppleIIeMachine"
if /I "%~1"=="iie"  set "ARGS=--rom=%DEFAULT_IIE%"
if /I "%~1"=="ii+"  set "ARGS=--rom=%DEFAULT_IIPLUS%"
if /I "%~1"=="iiplus" set "ARGS=--rom=%DEFAULT_IIPLUS%"

"%RUNNER%" --dll "%APPLEII_DLL%" --machine %MACHINE% %ARGS%

endlocal
