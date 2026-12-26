@echo off
REM ---------------------------------------------------------------------------
REM start-bbc.bat  [variant]  [fileserver-host]
REM
REM Launches a BBC Micro in the retrocore-cli runner with Econet AUN networking
REM configured. Econet is MACHINE-OWNED: the BBC machine class instantiates the
REM Econet UDP link as a device from these --econet-* options, so no host-side
REM wiring is needed (the same options work in the Avalonia / CLI hosts too).
REM
REM   variant           BBC model id (default: bbcmicro = Model B). One of:
REM                       bbcmicro          BBC Micro Model B
REM                       bbcmicroa         BBC Micro Model A
REM                       bbcmicrobplus64   BBC Micro Model B+ 64K
REM                       bbcmicrobplus128  BBC Micro Model B+ 128K
REM                       bbcmaster128      BBC Master 128
REM   fileserver-host   AUN file-server IP / host (default: 127.0.0.1).
REM
REM Econet config applied: AUN over UDP, server station 254 at <host>:32768,
REM local station = this host's IP last octet (the AUN convention; 1 for a
REM loopback server, so it matches what RetroFS records for 127.0.0.1).
REM
REM Examples:
REM   start-bbc.bat
REM   start-bbc.bat bbcmaster128
REM   start-bbc.bat bbcmicro 192.168.1.50
REM
REM Requires the OS / BASIC / DNFS ROMs under
REM   <Documents>\RetroCore\Machines\BBCMicro\ROMs
REM At the BASIC ">" prompt, type  *NET  then  *I AM SYST <password>  to log in.
REM ---------------------------------------------------------------------------
setlocal

set "VARIANT=%~1"
if "%VARIANT%"=="" set "VARIANT=bbcmicro"
set "FSHOST=%~2"
if "%FSHOST%"=="" set "FSHOST=127.0.0.1"

echo [start-bbc] Machine : %VARIANT%
echo [start-bbc] Econet  : AUN, server 254 at %FSHOST%:32768, local station = host IP last octet (auto)
echo.

dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine %VARIANT% --econet-host=%FSHOST% --econet-port=32768 --econet-server=254 --econet-station=auto --econet-format=aun --mcp
