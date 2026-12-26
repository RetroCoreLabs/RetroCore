@echo off
REM ---------------------------------------------------------------------------
REM start-coco3.bat
REM Builds (Release) and launches the Tandy Color Computer 3 in the retrocore-cli
REM runner, set up to boot NitrOS-9 Level 2 from the Glenside IDE hard disk with
REM GIME native video.
REM
REM Like start-dragon64.bat: it auto-creates the 'coco3' machine, then a generated
REM startup script mounts media and runs. IDE hard disk is always mounted when found.
REM Boot path depends on floppy:
REM   Floppy present: mount 68EMU.dsk — boot from floppy (no HDB-DOS ROM).
REM   No floppy:    load hdblba.rom — boot IDE/HD via DOS at HDB-DOS OK prompt.
REM Media is resolved from the per-user RetroCore machine home:
REM   <Documents>\RetroCore\Machines\Coco\Media\Disks\68EMU.dsk
REM   <Documents>\RetroCore\Machines\Coco\ROMs\hdblba.rom
REM   <Documents>\RetroCore\Machines\Coco\Media\HardDisks\68IDE.VHD
REM
REM NOTE: the CoCo 3 does NOT auto-boot. Once the
REM   DISK EXTENDED COLOR BASIC ... HDB-DOS ... LBA / OK
REM prompt appears in the window, type  DOS  and press ENTER to start NitrOS-9.
REM NitrOS-9 then switches to its GIME native 80-column screen.
REM (Press F12 to toggle the CLI overlay; the retrocore MCP is on too.)
REM
REM Get hdblba.rom + 68IDE.VHD from https://github.com/n6il/eou_ide (the NitrOS-9
REM "Ease Of Use" GlensideIDE distribution).
REM
REM --mcp is enabled. --dap is intentionally NOT enabled here (combined with
REM --machine it holds the CPU paused at entry, so the CoCo would never boot). To
REM debug, pass it through:  start-coco3.bat --dap
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Locate the Coco machine home (OneDrive-aware, like the emulator) ---
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "COCO=%DOCS%\RetroCore\Machines\Coco"

REM --- HDB-DOS LBA controller ROM (drives the Glenside IDE) ---
set "HDBROM=%COCO%\ROMs\hdblba.rom"

REM --- IDE / CompactFlash hard-disk image (always mounted when present) ---
set "HDD=%COCO%\Media\HardDisks\68IDE.VHD"
set "VHD="
for %%F in ("%COCO%\Media\HardDisks\68IDE.VHD" "%HDD%" "%COCO%\Media\HardDisks\*.vhd" "%COCO%\Media\HardDisks\*.img") do (
    if not defined VHD if exist "%%~fF" set "VHD=%%~fF"
)
REM --- Floppy image (when present, boot from floppy — no HDB-DOS ROM needed) ---
REM set "DISK=%COCO%\Media\Disks\68EMU.dsk"

REM --- Generate the startup script ---
set "SCRIPT=%TEMP%\start-coco3.cli"
type nul > "%SCRIPT%"

if exist "%DISK%" (
    echo machine.mount disk "!DISK!">> "%SCRIPT%"
    echo [start-coco3] Floppy boot: !DISK!
) else (
    if exist "%HDBROM%" (
        echo machine.rom disk "!HDBROM!">> "%SCRIPT%"
        echo [start-coco3] Disk ROM : !HDBROM!
    ) else (
        echo [start-coco3] WARNING: hdblba.rom not found at "%HDBROM%"
        echo [start-coco3]   Required for IDE/HD boot. Get it from https://github.com/n6il/eou_ide
    )
)
if defined VHD (
    echo machine.mount ide "!VHD!">> "%SCRIPT%"
    echo [start-coco3] IDE image: !VHD!
) else (
    echo [start-coco3] WARNING: hard disk image not found under "%COCO%\Media\HardDisks"
    echo [start-coco3]   Expected e.g. "%HDD%"
    echo [start-coco3]   Get it from https://github.com/n6il/eou_ide
)
if exist "%DISK%" (
    set "BOOTREADY=1"
) else if exist "%HDBROM%" if defined VHD (
    set "BOOTREADY=1"
)
if defined BOOTREADY (
    echo.
    echo [start-coco3] At the OK prompt, type  DOS  and press ENTER to boot NitrOS-9.
    echo.
)
echo machine.run>> "%SCRIPT%"

dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine coco3 --script "%SCRIPT%" --mcp %*
