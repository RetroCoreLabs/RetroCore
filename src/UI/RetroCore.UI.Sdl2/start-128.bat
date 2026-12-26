@echo off
REM ---------------------------------------------------------------------------
REM start-128.bat
REM Builds (Release) and launches the Commodore 128 (native mode) in the
REM retrocore-cli runner. Boots straight to the BASIC 7.0 "READY." prompt on the
REM 40-column VIC-IIe screen.
REM
REM No disk is attached at boot. The machine already exposes four IEC disk
REM drives (devices 8-11, HLE fast-LOAD path), so you can attach a disk LIVE:
REM press F12 to open the CLI overlay and run, e.g.
REM   machine.mount drive "C:\path\to\game.d64"          (device 8 = unit 0)
REM   machine.mount drive "C:\path\to\other.d64" 1       (device 9 = unit 1)
REM then back in BASIC:  LOAD"*",8   then  RUN
REM List slots/units any time with:  machine.slots
REM
REM NOTE: this HLE drive path does NOT boot CP/M. CP/M requires the genuine-ROM
REM 1571 over the burst (fast-serial) path, which is not yet attachable from the
REM production machine/CLI (see start-c128cpm.bat and
REM src\docs\architecture\iec-device-slots-design.md). Use start-128.bat
REM for native C128 / C64-mode / BASIC 7.0 work and disk LOADing.
REM
REM Needs genuine C128 ROMs (BASIC-lo/hi, KERNAL, CHARGEN) in the machine ROMs
REM home:  %USERPROFILE%\Documents\RetroCore\Machines\C128\ROMs\
REM
REM Press F12 to toggle the CLI overlay; the retrocore MCP is on (--mcp).
REM
REM --dap is intentionally NOT enabled here (combined with --machine it holds the
REM CPU paused at entry, so the C128 would never boot). To debug:  start-128.bat --dap
REM ---------------------------------------------------------------------------
setlocal

REM --- Generate the startup script: nothing to mount, just run ---
set "SCRIPT=%TEMP%\start-128.cli"
echo machine.run> "%SCRIPT%"

echo.
echo [start-128] Booting the Commodore 128 to BASIC 7.0 (no disk attached).
echo [start-128] Press F12, then  machine.mount drive "PATH.d64"  to attach a disk.
echo.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine c128 --script "%SCRIPT%" --mcp %*
