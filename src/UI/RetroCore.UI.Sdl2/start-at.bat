@echo off
REM ---------------------------------------------------------------------------
REM start-at.bat
REM Builds (Release) and launches the IBM PC/AT (Intel 80286, machine id
REM 'pcat286') in the retrocore-cli runner with a PC-DOS boot floppy in drive A:
REM and a hard disk wired to C: before run.
REM
REM Like start-xt.bat: it auto-creates the 'pcat286' machine, mounts the floppy
REM + hard disk via a generated startup script, then runs. Media is resolved from
REM the per-user RetroCore machine home (FolderName = "PCAT"):
REM   <Documents>\RetroCore\Machines\PCAT\Media\Disks\*.img        (floppy A:)
REM   <Documents>\RetroCore\Machines\PCAT\Media\HardDisks\hd10.img (hard disk C:)
REM The hard-disk image is CREATED (blank, 10 MB) if it does not exist yet, ready
REM to FDISK + FORMAT. The hard-disk slot is file-backed, so FDISK/FORMAT PERSIST
REM across restarts.
REM
REM Boot order is FLOPPY-FIRST then HARD DISK (real PC/AT A: -> C:). With the DOS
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
REM CPU paused at entry and never POST). To debug:  start-at.bat --dap
REM
REM ROM: needs a real/clone 286 AT BIOS in "%AT%\ROMs" (the RomManager looks for
REM atbios.rom / ami286.rom / ibm5170.rom / bios.rom, or a roms.override.json
REM pointing at a specific image). There is NO legally-clean open 286 BIOS, so the
REM image must be supplied by the user.
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Locate the PC/AT machine home ---
REM Resolve the REAL Documents folder from the registry (follows OneDrive
REM redirection exactly like the emulator's SpecialFolder.MyDocuments). Fall back
REM to %USERPROFILE%\Documents.
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "AT=%DOCS%\RetroCore\Machines\PCAT"

REM --- Find the PC-DOS boot floppy (drive A:) ---
REM Prefer pcdos330.img; fall back to the first .img / .ima / .dsk under Media\Disks.
set "FLOPPY="
if exist "%AT%\Media\Disks\pcdos330.img" set "FLOPPY=%AT%\Media\Disks\pcdos330.img"
if not defined FLOPPY for %%F in ("%AT%\Media\Disks\*.img" "%AT%\Media\Disks\*.ima" "%AT%\Media\Disks\*.dsk") do (
    if not defined FLOPPY if exist "%%~fF" set "FLOPPY=%%~fF"
)

REM --- Seed a boot floppy into the PCAT home if none is present yet ---
REM The PCAT machine home is SEPARATE from PC/XT (start-xt), so a fresh PCAT
REM folder has no Media\Disks and start-at would find no floppy. Seed pcdos330.img
REM from the PCXT home first, then from the repo FDC test fixture.
if not defined FLOPPY (
    if not exist "%AT%\Media\Disks" mkdir "%AT%\Media\Disks"
    set "SEED="
    if exist "%DOCS%\RetroCore\Machines\PCXT\Media\Disks\pcdos330.img" set "SEED=%DOCS%\RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"
    if not defined SEED if exist "%~dp0..\..\Emulated.Tests\Intel\FDC\TestData\pcdos330.img" set "SEED=%~dp0..\..\Emulated.Tests\Intel\FDC\TestData\pcdos330.img"
    if defined SEED (
        copy /y "!SEED!" "%AT%\Media\Disks\pcdos330.img" >nul
        set "FLOPPY=%AT%\Media\Disks\pcdos330.img"
        echo [start-at] Seeded boot floppy into PCAT home from: !SEED!
    )
)

REM --- Ensure the hard-disk image exists (drive C:) ---
REM 10 MB blank (zero-filled) = an unpartitioned disk DOS 3.30 can FDISK + FORMAT.
REM fsutil createnew makes an exact-size zero-filled file (no admin needed).
REM Size the blank image to EXACTLY IBM AT fixed-disk type 1 (306 cyl x 4 heads x
REM 17 spt x 512 = 10 653 696 bytes). The 286 BIOS addresses the disk purely from the
REM CMOS drive type, so a type-aligned image means the whole geometry is file-backed
REM and FDISK/FORMAT persist across restarts. (A non-aligned size still works but the
REM last few cylinders live only in RAM until the file is re-created at the type size.)
set "HDD=%AT%\Media\HardDisks\hd10.img"
if not exist "%AT%\Media\HardDisks" mkdir "%AT%\Media\HardDisks"
if not exist "%HDD%" (
    fsutil file createnew "%HDD%" 10653696 >nul
    echo [start-at] Created blank 10 MB hard disk ^(AT type 1, 306/4/17^): !HDD!
)

REM --- Pin the BIOS to the Award 286 image via roms.override.json ---
REM The RomManager resolves the "bios" slot by matching candidate filenames in
REM order (atbios.rom, openat.rom, ami286.rom, ibm5170.rom, bios.rom). If several
REM AT BIOS images sit in "%AT%\ROMs" the FIRST match wins (e.g. atbios.rom =
REM SysVue), which is NOT what we want here. Write an override pointing explicitly
REM at the Award 286 image so this launcher always boots Award. Delete/edit
REM "%AT%\roms.override.json" to pick a different BIOS.
set "AWARD=%AT%\ROMs\sweep_award286.rom"
if exist "%AWARD%" (
    set "AWARDFS=%AWARD:\=/%"
    > "%AT%\roms.override.json" echo { "bios": "!AWARDFS!" }
    echo [start-at] BIOS pinned to Award 286: !AWARD!
) else (
    echo [start-at] WARNING: sweep_award286.rom not found in "%AT%\ROMs"
    echo [start-at]          BIOS will fall back to the first matching AT ROM ^(may be SysVue^).
)

REM --- Generate the startup script: mount A: + C: while paused, then run ---
set "SCRIPT=%TEMP%\start-at.cli"
type nul > "%SCRIPT%"
if defined FLOPPY (
    echo machine.mount floppy "!FLOPPY!">> "%SCRIPT%"
    echo [start-at] Floppy A: : !FLOPPY!
) else (
    echo [start-at] WARNING: no boot floppy found under "%AT%\Media\Disks"
    echo [start-at]          (put pcdos330.img there to boot DOS from A:)
)
echo machine.mount hdd "!HDD!">> "%SCRIPT%"
echo [start-at] Hard disk C: : !HDD!  ^(file-backed, persistent^)
echo machine.run>> "%SCRIPT%"

echo.
echo [start-at] Booting IBM PC/AT (80286). Needs a 286 AT BIOS in "%AT%\ROMs".
echo [start-at] First time: A^>FDISK  then reset, A^>FORMAT C: /S, unmount floppy, reset.
echo.

REM --- Force a FRESH build so a code change is never masked by a stale binary ---
REM `dotnet run` normally does an INCREMENTAL build, which can occasionally miss a
REM change in a transitively-referenced project (e.g. the uPD765 FDC in Chips.Nec,
REM reached via Machines.PCAT) and launch a stale DLL. Build once with
REM --no-incremental (rebuilds the whole project graph from scratch), then run with
REM --no-build so we launch exactly what we just built. Set START_AT_FASTBUILD=1 to
REM skip the clean rebuild and fall back to the quick incremental `dotnet run`.
REM NOTE: label-based flow (not parenthesised if-blocks) so cmd never mis-parses this.
set "SDL2PROJ=%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj"
if "%START_AT_FASTBUILD%"=="1" goto :fastrun

echo [start-at] Clean rebuild (no-incremental) so no stale binary is launched...
dotnet build -c Release --no-incremental "%SDL2PROJ%"
if errorlevel 1 goto :buildfail
dotnet run -c Release --no-build --project "%SDL2PROJ%" -- --machine pcat286 --script "%SCRIPT%" --mcp %*
goto :done

:fastrun
echo [start-at] FASTBUILD=1 - incremental run (may reuse cached binaries).
dotnet run -c Release --project "%SDL2PROJ%" -- --machine pcat286 --script "%SCRIPT%" --mcp %*
goto :done

:buildfail
echo [start-at] BUILD FAILED - not launching. Fix the build errors above.
exit /b 1

:done
