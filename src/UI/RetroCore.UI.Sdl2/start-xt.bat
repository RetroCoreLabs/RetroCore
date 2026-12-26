@echo off
REM ---------------------------------------------------------------------------
REM start-xt.bat
REM Builds (Release) and launches the IBM PC/XT in the retrocore-cli
REM runner with a PC-DOS boot floppy in drive A: and a hard disk wired to C:
REM before run.
REM
REM Like start-dragon64.bat: it auto-creates the 'pcxt' machine, mounts the
REM floppy + hard disk via a generated startup script, then runs. Media is resolved
REM from the per-user RetroCore machine home:
REM   <Documents>\RetroCore\Machines\PCXT\Media\Disks\*.img        (floppy A:)
REM   <Documents>\RetroCore\Machines\PCXT\Media\HardDisks\hd10.img (hard disk C:)
REM The hard-disk image is CREATED (blank, 10 MB) if it does not exist yet, ready to
REM FDISK + FORMAT. The hard-disk slot is file-backed, so FDISK/FORMAT PERSIST across
REM restarts. (To use a throwaway RAM disk instead, see the --storage note below.)
REM
REM Boot order is FLOPPY-FIRST then HARD DISK (real PC/XT A: -> C:). With the DOS
REM floppy in A: it boots DOS from the floppy. To boot from C: instead, eject the
REM floppy (machine.unmount floppy) then machine.reset.
REM
REM   First-time hard-disk install (one session):
REM     A>FDISK            (create primary DOS partition, active; ESC)
REM     machine.reset      (in the F12 CLI overlay; floppy still boots)
REM     A>FORMAT C: /S     (format + transfer system)
REM     machine.unmount floppy
REM     machine.reset      (now boots C:)
REM
REM Press F12 to toggle the CLI overlay; the retrocore MCP is on (--mcp).
REM --dap is intentionally NOT enabled (combined with --machine it would hold the
REM CPU paused at entry and never POST). To debug:  start-xt.bat --dap
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Locate the PC/XT machine home ---
REM Resolve the REAL Documents folder from the registry (follows OneDrive
REM redirection exactly like the emulator's SpecialFolder.MyDocuments). Fall back
REM to %USERPROFILE%\Documents.
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "GEN=%DOCS%\RetroCore\Machines\PCXT"

REM --- Find the PC-DOS boot floppy (drive A:) ---
REM Prefer pcdos330.img; fall back to the first .img / .ima / .dsk under Media\Disks.
set "FLOPPY="
if exist "%GEN%\Media\Disks\pcdos330.img" set "FLOPPY=%GEN%\Media\Disks\pcdos330.img"
if not defined FLOPPY for %%F in ("%GEN%\Media\Disks\*.img" "%GEN%\Media\Disks\*.ima" "%GEN%\Media\Disks\*.dsk") do (
    if not defined FLOPPY if exist "%%~fF" set "FLOPPY=%%~fF"
)

REM --- Ensure the hard-disk image exists (drive C:) ---
REM 10 MB blank (zero-filled) = an unpartitioned disk DOS 3.30 can FDISK + FORMAT.
REM fsutil createnew makes an exact-size zero-filled file (no admin needed).
set "HDD=%GEN%\Media\HardDisks\hd10.img"
if not exist "%GEN%\Media\HardDisks" mkdir "%GEN%\Media\HardDisks"
if not exist "%HDD%" (
    fsutil file createnew "%HDD%" 10485760 >nul
    echo [start-xt] Created blank 10 MB hard disk: !HDD!
)

REM --- Generate the startup script: mount A: + C: while paused, then run ---
set "SCRIPT=%TEMP%\start-xt.cli"
type nul > "%SCRIPT%"
if defined FLOPPY (
    echo machine.mount floppy "!FLOPPY!">> "%SCRIPT%"
    echo [start-xt] Floppy A: : !FLOPPY!
) else (
    echo [start-xt] WARNING: no boot floppy found under "%GEN%\Media\Disks"
    echo [start-xt]          (put pcdos330.img there to boot DOS from A:)
)
echo machine.mount hdd "!HDD!">> "%SCRIPT%"
echo [start-xt] Hard disk C: : !HDD!  ^(file-backed, persistent^)
echo machine.run>> "%SCRIPT%"

echo.
echo [start-xt] Booting IBM PC/XT (GLaBIOS). Needs glabios.rom in "%GEN%\ROMs".
echo [start-xt] First time: A^>FDISK  then reset, A^>FORMAT C: /S, unmount floppy, reset.
echo.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine pcxt --script "%SCRIPT%" --mcp %*
