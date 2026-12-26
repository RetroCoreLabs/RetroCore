@echo off
rem ─────────────────────────────────────────────────────────────────────────────
rem  RetroCore — Avalonia desktop front end launcher (Windows)
rem
rem  Usage:
rem    start-retrocore.bat                  Launch the app.
rem    start-retrocore.bat --script foo.cli Run a CLI script after the default boot.
rem
rem  The script file accepts every console command (machine.switch, machine.mount,
rem  dbg breakpoints, etc.), one per line.
rem ─────────────────────────────────────────────────────────────────────────────
setlocal
cd /d "%~dp0"
dotnet run -c Release --project "RetroCore.Desktop.csproj" -- %*
endlocal
