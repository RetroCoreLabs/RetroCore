@echo off
REM ---------------------------------------------------------------------------
REM start-c128cpm.bat
REM Builds (Release) and launches the Commodore 128 in the retrocore-cli runner,
REM configured to boot CP/M Plus from a genuine-ROM 1571 over the burst
REM (fast-serial) path.
REM
REM What this does that start-128.bat does NOT: it swaps the HLE drive at device
REM 8 for the genuine-ROM LLE 1571 (kind "lle1571") BEFORE running. Attaching that
REM kind carries the validated C128 CP/M burst wiring (CIA1 <-> drive-CIA whole-byte
REM fast-serial, Z80-first boot, HLE KERNAL trap disabled). The startup script then
REM mounts the CP/M system disk into that drive and runs.
REM
REM PREREQUISITES:
REM   1. The genuine 32 KB 1571 ROM in the drive ROMs folder, e.g.
REM        %USERPROFILE%\Documents\RetroCore\Drives\1571\ROMs\1571-rom.310654-05.bin
REM      (the lle1571 kind auto-resolves the ROM from there). Without a real ROM the
REM      drive constructs inert and CP/M will not boot.
REM   2. The C128 system ROMs (BASIC-lo/hi, KERNAL, CHARGEN) in
REM        %USERPROFILE%\Documents\RetroCore\Machines\C128\ROMs\
REM   3. A CP/M Plus .d64 (default path below). Override by passing it as the FIRST
REM      argument:  start-c128cpm.bat "C:\path\to\cpm.d64"
REM
REM CP/M Plus signs on over burst and reaches the "A>" CCP prompt on the VDC 80-column
REM screen (display 1). Getting here took: the Z80 BIOS overlay following the MMU bank
REM bits, 128 KB banked RAM, the 6502 store-phantom-read fix, and mapping the LLE-1571's
REM WD1770 FDC (\$2000). See src\docs\multi-cpu-dap-debugging.md.
REM
REM Press F12 to toggle the CLI overlay; the retrocore MCP is on (--mcp).
REM ---------------------------------------------------------------------------
setlocal

REM --- CP/M system disk: first argument overrides the default. Otherwise probe the
REM     RetroCore media root under BOTH the OneDrive-redirected Documents and the plain
REM     Documents (the app resolves the OneDrive path via RetroCorePaths; a plain
REM     %USERPROFILE%\Documents misses it when Documents is redirected to OneDrive). ---
set "CPMDISK=%~1"
if not "%CPMDISK%"=="" goto :have_disk

set "DISKREL=RetroCore\Machines\C128\Disks\cpm.system.622-3282252.d64"
if defined OneDrive if exist "%OneDrive%\Documents\%DISKREL%" set "CPMDISK=%OneDrive%\Documents\%DISKREL%"
if not defined CPMDISK if exist "%USERPROFILE%\Documents\%DISKREL%" set "CPMDISK=%USERPROFILE%\Documents\%DISKREL%"

:have_disk
if not defined CPMDISK (
    echo [start-c128cpm] CP/M disk not found. Looked under:
    if defined OneDrive echo [start-c128cpm]    "%OneDrive%\Documents\%DISKREL%"
    echo [start-c128cpm]    "%USERPROFILE%\Documents\%DISKREL%"
    echo [start-c128cpm] Pass the .d64 path as the first argument, e.g.
    echo [start-c128cpm]    start-c128cpm.bat "C:\path\to\cpm.d64"
    exit /b 1
)
if not exist "%CPMDISK%" (
    echo [start-c128cpm] CP/M disk not found: "%CPMDISK%"
    echo [start-c128cpm] Pass the .d64 path as the first argument, e.g.
    echo [start-c128cpm]    start-c128cpm.bat "C:\path\to\cpm.d64"
    exit /b 1
)

REM --- Generate the startup script: attach the LLE 1571 at device 8, mount the
REM     CP/M disk into it, then run. The machine is created paused by --machine, so
REM     the attach + mount happen before the CPU starts. ---
REM     display.show 1 switches the single SDL window from the VIC 40-column screen
REM     (index 0) to the VDC 80-column screen (index 1) where CP/M Plus renders, so
REM     the sign-on is visible immediately. Switch back any time with:  display.show 0
REM     (list heads with  display.list  ; cycle with  display.next).
REM     --machine-args "--column=80" (on the launch line below) sets the C128 40/80 DISPLAY key
REM     to 80-column BEFORE the boot, so CP/M drives the VDC 80-column console (display 1) instead
REM     of the VIC-II 40-column screen. Use --column=80 (or drop it) to boot CP/M on the 40-col VIC.
set "SCRIPT=%TEMP%\start-c128cpm.cli"
echo machine.iec.attach 8 lle1571> "%SCRIPT%"
REM Enable a per-CPU DAP server for the LLE-1571 drive's own 6502 (now that it exists) on port
REM 4713, so its burst/CCP-load code can be debugged independently of the 8502 (4711) / Z80 (4712).
echo dap.cpu.enable drive8 --port 4713>> "%SCRIPT%"
echo machine.mount drive "%CPMDISK%">> "%SCRIPT%"
echo machine.run>> "%SCRIPT%"
echo display.show 1>> "%SCRIPT%"

echo.
echo [start-c128cpm] Booting the Commodore 128 into CP/M Plus (genuine 1571 over burst).
echo [start-c128cpm] Disk: "%CPMDISK%"
echo [start-c128cpm] The window auto-switches to the 80-column VDC screen (display.show 1)
echo [start-c128cpm] for the CP/M Plus sign-on. Use  display.show 0  for the 40-col VIC screen.
echo.
REM Boots in 80-COLUMN mode (VDC, display 1): C128 CP/M 3.0 now reaches the A> prompt there.
REM (--column=40 boots the 40-col VIC console instead; that path still has a residual render issue.)
REM --dap: bind the DAP debug server so a debugger (or the dap MCP) can attach. Combined with
REM --machine it holds the 8502 PAUSED at entry until a client connects and continues, so the
REM CP/M boot only runs once the debugger sends "continue" (mcp debug_connect + debug_continue).
REM --mcp: the retrocore MCP (cli_run / display.show / host.* / cpu.*) drives the live machine.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine c128 --machine-args "--column=80" --script "%SCRIPT%" --mcp --dap --dap-cpu z80=4712
