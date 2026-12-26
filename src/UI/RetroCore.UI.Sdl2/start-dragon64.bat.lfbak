@echo off
REM ---------------------------------------------------------------------------
REM start-dragon64.bat
REM Builds (Release) and launches the Dragon 64 in the retrocore-cli runner with a
REM NitrOS-9 boot floppy mounted in DragonDOS drive 0 before run.
REM
REM Like start-atarist.bat, but it auto-creates the 'dragon64' machine, mounts
REM the floppy via a generated startup script, then runs. Mounting the disk
REM auto-inserts the DragonDOS cartridge (the WD2797 lives on it) and schedules
REM the controller for Accurate /INTRQ timing. Media is resolved from the
REM per-user RetroCore machine home:
REM   <Documents>\RetroCore\Machines\Dragon64\Media\Disks\Drives\*.dsk
REM
REM NOTE: the Dragon does NOT auto-boot from disk. Once the green
REM   DRAGONDOS 1.0 / OK
REM prompt appears in the window, type  BOOT  and press ENTER to start NitrOS-9.
REM (Press F12 to toggle the CLI overlay; the retrocore MCP is on too.)
REM
REM --mcp is enabled (like start-cli.bat). --dap is intentionally NOT enabled
REM here: combined with --machine it holds the CPU paused at entry waiting for a
REM debugger, which would stop the Dragon from ever booting. If you want to
REM debug, pass it through:  start-dragon64.bat --dap
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Locate the Dragon64 machine home ---
REM Resolve the REAL Documents folder from the registry (the "Shell Folders" key
REM holds the expanded path, so this follows OneDrive redirection exactly like the
REM emulator's SpecialFolder.MyDocuments). Fall back to %USERPROFILE%\Documents.
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "DRAGON64=%DOCS%\RetroCore\Machines\Dragon64"

REM --- Find the NitrOS-9 boot floppy ---
REM Prefer the 40-track SINGLE-sided image (nos96809l1*40s_1*.dsk) — single-sided
REM auto-detects geometry correctly; the double-sided 40d/80d images mis-detect.
REM Fall back to the first .dsk under the drives folder.
set "FLOPPY="
for %%F in ("%DRAGON64%\Media\Disks\Drives\nos96809l1*40s_1*.dsk") do (
    if not defined FLOPPY if exist "%%~fF" set "FLOPPY=%%~fF"
)
if not defined FLOPPY for %%F in ("%DRAGON64%\Media\Disks\Drives\*.dsk" "%DRAGON64%\Media\Disks\*.dsk") do (
    if not defined FLOPPY if exist "%%~fF" set "FLOPPY=%%~fF"
)

REM --- Generate the startup script: mount the floppy while paused, then run ---
set "SCRIPT=%TEMP%\start-dragon64.cli"
type nul > "%SCRIPT%"
if defined FLOPPY (
    echo machine.mount disk "!FLOPPY!">> "%SCRIPT%"
    echo [start-dragon64] Floppy : !FLOPPY!
) else (
    echo [start-dragon64] WARNING: no .dsk found under "%DRAGON64%\Media\Disks\Drives"
)
echo machine.run>> "%SCRIPT%"

echo.
echo [start-dragon64] At the DRAGONDOS 1.0 / OK prompt, type BOOT and press ENTER.
echo.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine dragon64 --script "%SCRIPT%" --mcp %*
