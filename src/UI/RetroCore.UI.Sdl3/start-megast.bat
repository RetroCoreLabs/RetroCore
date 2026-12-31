@echo off
REM ---------------------------------------------------------------------------
REM start-megast.bat
REM Builds (Release) and launches the Atari Mega ST (ST + BLiTTER) in the
REM retrocore-cli runner with a FLOPPY (drive A:) and an ACSI HARD DISK (drive C:)
REM mounted before boot.
REM
REM The Mega ST is an Atari ST fitted with the BLiTTER block-transfer
REM coprocessor; it shares the AtariST media folder, so the same disks / ROMs are
REM used. Like start-atarist.bat, it auto-creates the 'megast' machine, mounts the
REM media via a generated startup script, then runs. Media is resolved from the
REM per-user RetroCore machine home:
REM   <Documents>\RetroCore\Machines\AtariST\Media\Disks\*.st          (floppy A:)
REM   <Documents>\RetroCore\Machines\AtariST\HardDisks\sdcard-acsi.img (ACSI C:)
REM
REM --mcp is enabled (like start-cli.bat). --dap is intentionally NOT enabled
REM here: combined with --machine it holds the CPU paused at entry waiting for a
REM debugger, which would stop the Mega ST from ever booting. If you want to
REM debug, pass it through:  start-megast.bat --dap
REM
REM Extra args are forwarded to the runner (and on to the machine), so:
REM   start-megast.bat --monitor=color        boot 320x200x16 colour (RGB monitor)
REM   start-megast.bat --monitor=monochrome   boot 640x400 mono (default)
REM   start-megast.bat --rom=tos              use original Atari TOS instead of EmuTOS
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Locate the AtariST machine home (the Mega ST shares the AtariST media) ---
REM Resolve the REAL Documents folder from the registry (the "Shell Folders" key
REM holds the expanded path, so this follows OneDrive redirection exactly like the
REM emulator's SpecialFolder.MyDocuments). Fall back to %USERPROFILE%\Documents.
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "ATARIST=%DOCS%\RetroCore\Machines\AtariST"

set "HDD=%ATARIST%\HardDisks\sdcard-acsi.img"

REM --- Choose the floppy image for drive A: ---
REM Preferred image (mounted if present), otherwise the first .st/.msa found.
set "FLOPPY=%ATARIST%\Media\Disks\ST_UK-_ca026249-002 rev d_1987.ST"
REM set "FLOPPY=%ATARIST%\Media\Disks\tos206uk-english-disk-10-01-1991-requires_tos_1_04_or_later.st"
if not exist "%FLOPPY%" (
    set "FLOPPY="
    for %%F in ("%ATARIST%\Media\Disks\*.st" "%ATARIST%\Media\Disks\*.msa") do (
        if not defined FLOPPY if exist "%%~fF" set "FLOPPY=%%~fF"
    )
)

REM --- Generate the startup script: mount media while paused, then run ---
set "SCRIPT=%TEMP%\start-megast.cli"
type nul > "%SCRIPT%"
if exist "%HDD%" (
    echo machine.mount acsi0 "%HDD%">> "%SCRIPT%"
    echo [start-megast] HDD    : %HDD%
) else (
    echo [start-megast] WARNING: ACSI HDD image not found: %HDD%
)
if defined FLOPPY (
    echo machine.mount floppy0 "!FLOPPY!">> "%SCRIPT%"
    echo [start-megast] Floppy : !FLOPPY!
) else (
    echo [start-megast] WARNING: no floppy image found under "%ATARIST%\Media\Disks"
)
echo machine.run>> "%SCRIPT%"

echo.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine megast --script "%SCRIPT%" --mcp %*
