@echo off
REM ---------------------------------------------------------------------------
REM start-sun3.bat
REM Builds (Release) and launches the Sun-3/60 in the retrocore-cli runner with a
REM SunOS SCSI disk mounted and the on-board "le" (AMD Am7990 LANCE) Ethernet
REM BRIDGED to a real host adapter via pcap. The PROM EEPROM is seeded to
REM default-boot from "sd" (SCSI disk), so once the disk is mounted and the
REM machine runs it boots SunOS 4.1.1 to the multi-user `login:` prompt — and
REM because the "le" is bridged to your LAN, the guest is on the network.
REM
REM   Requirements for the pcap bridge:
REM     - Npcap installed (https://npcap.com, "WinPcap API-compatible" mode) and
REM       this host run AS ADMINISTRATOR (raw capture needs elevation).
REM     - The adapter you bridge must be on the LAN you want the Sun to join.
REM     - The guest's own networking (DHCP / RARP / static) is configured INSIDE
REM       SunOS; the bridge just carries its Ethernet frames to the real wire.
REM
REM   Disk image: drop a bootable SunOS SCSI image under
REM     <Documents>\RetroCore\Machines\Sun3\Media\Disks\   (*.img / *.dsk)
REM   The first one found is mounted on hdd unit 0 (the "sd" boot device).
REM
REM   *** PICK THE RIGHT ADAPTER ***  The Sun only reaches your LAN if it is bridged
REM   to the adapter that actually carries your network. The most reliable selector is
REM   the adapter's IP address. For a Hyper-V external switch this is the
REM   "vEthernet (External)" adapter — e.g. 192.168.1.180. Set it like this:
REM       set SUN3NET=192.168.1.180  &  start-sun3.bat
REM   (SUN3NET matches by IP, by adapter name, or by a description substring such as
REM   "vEthernet". Run net.devices in the overlay to see every adapter WITH its IP.)
REM
REM Usage:
REM   set SUN3NET=192.168.1.180 & start-sun3.bat   -> bridge the adapter at that IP (RECOMMENDED)
REM   start-sun3.bat                               -> boot WITHOUT networking (does not guess an
REM                                                   adapter); see the net.devices list, then
REM                                                   net.pcap <ip> in the F12 overlay
REM   set NETIDX=5 & set NETIDX_FORCE=1 & start-sun3.bat  -> bridge adapter #5 by index
REM   set SUN3DISK=D:\images\sunos.img & start-sun3.bat   -> use a specific disk image
REM   Once running, press F12 for the CLI overlay and type:
REM     net.devices   net.pcap 192.168.1.180   net.status   net.off
REM
REM --mcp is enabled. --dap is intentionally NOT enabled (with --machine it would
REM hold the CPU paused at entry and the Sun would never boot).
REM ---------------------------------------------------------------------------
setlocal enabledelayedexpansion

REM --- Which host adapter to bridge (1-based index into net.devices). Default 1. ---
if not defined NETIDX set "NETIDX=1"

REM --- Locate the Sun-3 machine home (follows OneDrive redirection like the emulator). ---
set "DOCS="
for /f "tokens=2,*" %%A in ('reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders" /v Personal 2^>nul ^| find "REG_SZ"') do set "DOCS=%%B"
if not defined DOCS set "DOCS=%USERPROFILE%\Documents"
set "SUN3=%DOCS%\RetroCore\Machines\Sun3"
echo [start-sun3] Machine home : %SUN3%
echo [start-sun3] PROM expected : %SUN3%\ROMs  (Sun-3/60 v3.0.1 PROM)

REM --- Find a bootable SunOS SCSI disk image (or honour an explicit SUN3DISK). ---
REM The machine's media live under <home>\Media\<dir> (the MediaDirectory "Disks"),
REM so the boot images are in Sun3\Media\Disks (with \Disks as a legacy fallback).
if not defined SUN3DISK (
    for %%F in (
        "%SUN3%\Media\Disks\*.img" "%SUN3%\Media\Disks\*.dsk" "%SUN3%\Media\Disks\*.disk"
        "%SUN3%\Media\Disks\Drives\*.img" "%SUN3%\Media\Disks\Drives\*.dsk"
        "%SUN3%\Disks\*.img" "%SUN3%\Disks\*.dsk" "%SUN3%\Disks\*.disk"
    ) do (
        if not defined SUN3DISK if exist "%%~fF" set "SUN3DISK=%%~fF"
    )
)

REM --- Generate the startup script: mount disk, bridge Ethernet, then run (auto-boots). ---
set "SCRIPT=%TEMP%\start-sun3.cli"
type nul > "%SCRIPT%"
if defined SUN3DISK (
    echo machine.mount hdd "!SUN3DISK!">> "%SCRIPT%"
    echo machine.slots>> "%SCRIPT%"
    echo [start-sun3] Boot disk : !SUN3DISK!
) else (
    echo [start-sun3] WARNING: no SunOS disk image found under "%SUN3%\Media\Disks" — the PROM will stop at the ^> monitor.
    echo [start-sun3]          Drop a bootable *.img there, or set SUN3DISK=^<path^>.
)
echo net.devices>> "%SCRIPT%"
if defined SUN3NET (
    echo net.pcap "!SUN3NET!">> "%SCRIPT%"
    set "NETSEL=adapter matching '!SUN3NET!'"
) else if defined NETIDX_FORCE (
    echo net.pcap !NETIDX!>> "%SCRIPT%"
    set "NETSEL=adapter #!NETIDX! (forced by NETIDX_FORCE)"
) else (
    REM No target given: do NOT silently bridge the first adapter (often Wi-Fi, the wrong one).
    REM Leave networking off; the net.devices list above shows every adapter WITH its IP so the
    REM user can pick the right one with net.pcap <ip> in the F12 overlay, or set SUN3NET and re-run.
    set "NETSEL=NONE — set SUN3NET=^<ip^> (e.g. 192.168.1.180) and re-run, or use 'net.pcap ^<ip^>' in the overlay"
)
echo net.status>> "%SCRIPT%"
echo machine.run>> "%SCRIPT%"

echo.
echo [start-sun3] Bridging !NETSEL! to the Sun-3 "le" Ethernet.
echo [start-sun3] Booting SunOS from "sd" (SCSI disk) to the login: prompt.
echo [start-sun3] Press F12 for the overlay; 'net.devices' lists adapters, 'net.pcap N' re-bridges.
echo.

dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine sun3 --script "%SCRIPT%" --mcp %*
