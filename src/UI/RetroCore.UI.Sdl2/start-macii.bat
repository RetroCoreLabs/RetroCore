@echo off
REM ---------------------------------------------------------------------------
REM start-macii.bat
REM Builds (Release) and launches the Mac IIci in the retrocore-cli runner with a
REM bootable SCSI HARD DISK (SCSI ID 0) mounted before boot — the IIci boots
REM System 7 from it straight to the Finder desktop.
REM
REM Like start-atarist.bat, but it auto-creates the 'macIIci' machine, mounts the
REM media via a generated startup script, then runs. The ROM (368CADFE) and the
REM 342S0440-B ADB-modem PIC firmware are auto-loaded by the host from the
REM per-user RetroCore machine home. Media is resolved from the same home:
REM   <Documents>\RetroCore\Machines\Macintosh\Roms\368CADFE - Mac IIci.ROM   (PROM, auto)
REM   <Documents>\RetroCore\Machines\Macintosh\Roms\342s0440-b.bin            (ADB PIC fw, auto)
REM   <Documents>\RetroCore\Machines\Macintosh\Media\HardDisks\hd1.img        (SCSI ID 0, boot disk)
REM   <Documents>\RetroCore\Machines\Macintosh\Media\Disks\*.img|*.dsk        (floppy, optional)
REM
REM FLOPPY (optional): pass  floppy  as the FIRST argument to ALSO mount the
REM first floppy image found under Media\Disks into the internal SuperDrive
REM (slot 'floppy' unit 0):
REM   start-macii.bat                 boot from SCSI only (default)
REM   start-macii.bat floppy          boot from SCSI, with a floppy also inserted
REM
REM The SCSI disk is mounted READ-WRITE so the Mac OS can update the desktop
REM database / preferences like real hardware (matches start-atarist.bat). The
REM image IS modified by the guest; back it up if you want to keep it pristine.
REM
REM --mcp is enabled (like start-cli.bat). --dap is intentionally NOT enabled
REM here: combined with --machine it holds the CPU paused at entry waiting for a
REM debugger, which would stop the Mac from ever booting. If you want to debug,
REM pass it through:  start-macii.bat --dap
REM
REM Extra args are forwarded to the runner (and on to the machine), e.g.:
REM   start-macii.bat --mac-model=MacIIfx     present a different model ID strap
REM   start-macii.bat --mac-monitor=...       pick a monitor sense code
REM (Press F12 to toggle the CLI overlay; the retrocore MCP is on too.)
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Parse our own args: consume an optional leading 'floppy', forward the rest ---
REM 'floppy' (or --floppy) turns on the optional floppy mount; everything else is
REM passed straight through to the runner.
set "MOUNT_FLOPPY="
set "FWD="
:parsearg
if "%~1"=="" goto parsedone
if /i "%~1"=="floppy" (
    set "MOUNT_FLOPPY=1"
) else if /i "%~1"=="--floppy" (
    set "MOUNT_FLOPPY=1"
) else (
    set "FWD=!FWD! %1"
)
shift
goto parsearg
:parsedone

REM --- Locate the Macintosh machine home ---
REM Resolve the REAL Documents folder from the registry (the "Shell Folders" key
REM holds the expanded path, so this follows OneDrive redirection exactly like the
REM emulator's SpecialFolder.MyDocuments). Fall back to %USERPROFILE%\Documents.
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "MAC=%DOCS%\RetroCore\Machines\Macintosh"

REM --- Find the bootable SCSI hard-disk image (prefer hd1.img) ---
REM hd1.img is the Apple-partitioned System 7 boot disk verified to reach the
REM Finder desktop. Fall back to the first .img under Media\HardDisks.
set "HDD="
if exist "%MAC%\Media\HardDisks\hd1.img" set "HDD=%MAC%\Media\HardDisks\hd1.img"
if not defined HDD for %%F in ("%MAC%\Media\HardDisks\*.img") do (
    if not defined HDD if exist "%%~fF" set "HDD=%%~fF"
)

REM --- Find a floppy image (only used when 'floppy' was requested) ---
REM Prefer the System 7 install disk; fall back to the first .img / .dsk.
set "FLOPPY="
if defined MOUNT_FLOPPY (
    for %%F in ("%MAC%\Media\Disks\System 7*.img" "%MAC%\Media\Disks\*.img" "%MAC%\Media\Disks\*.dsk") do (
        if not defined FLOPPY if exist "%%~fF" set "FLOPPY=%%~fF"
    )
)

REM --- Generate the startup script: mount media while paused, then run ---
set "SCRIPT=%TEMP%\start-macii.cli"
type nul > "%SCRIPT%"
if defined HDD (
    echo machine.mount scsi "!HDD!">> "%SCRIPT%"
    echo [start-macii] SCSI HDD : !HDD!
) else (
    echo [start-macii] WARNING: no SCSI .img found under "%MAC%\Media\HardDisks" — the Mac has no boot disk.
)
if defined MOUNT_FLOPPY (
    if defined FLOPPY (
        echo machine.mount floppy "!FLOPPY!">> "%SCRIPT%"
        echo [start-macii] Floppy  : !FLOPPY!
    ) else (
        echo [start-macii] WARNING: floppy requested but no .img/.dsk found under "%MAC%\Media\Disks"
    )
)
echo machine.run>> "%SCRIPT%"

echo.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine macIIci --script "%SCRIPT%" --mcp !FWD!
