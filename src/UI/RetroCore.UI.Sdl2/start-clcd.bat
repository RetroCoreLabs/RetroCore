@echo off
REM ---------------------------------------------------------------------------
REM start-clcd.bat
REM Builds (Release) and launches the Commodore LCD prototype (1985) in the
REM retrocore-cli runner.
REM
REM The CLCD ships with an EMBEDDED 13apr prototype ROM set, so it boots out of
REM the box with NO setup. It comes up at the "BUILT IN APPLICATIONS" picker with
REM a LIVE clock (the MSM58321 RTC reads the host wall-clock time).
REM
REM To use your own ROM dumps instead, drop matching-size images in the firmware
REM home and they override the embedded set per socket:
REM   %USERPROFILE%\Documents\RetroCore\Machines\CommodoreLCD\ROMs\
REM     kizapr-u102.bin (U102 KERNAL), sizapr-u103.bin (U103 apps),
REM     sept-M-13apr-u104.bin (U104 WP), SS-CALC-13apr-u105.bin (U105 calc),
REM     lcd-char-rom-u16.bin (U16 char gen).
REM
REM Launching an app from the picker:
REM   * MOUSE / TOUCH - left-click an app name (COMMAND, BASIC, WORDPROC,
REM     TERMINAL, MEMOPAD, CALC, CALCSHEET) to launch it. The click is hit-tested
REM     against the on-screen text the ROM drew (the prototype has no real
REM     touchscreen; this is a faithful-to-content host launcher).
REM   * KEYBOARD - navigate the menu, or once in BASIC use the soft-key bar to
REM     drive the V1541 RAM disk (F3 = DIRECTORY, F5 = DSAVE", F2 = DLOAD").
REM
REM The display is interactive AS SOON AS it boots (the CLI overlay starts closed
REM when a machine is auto-attached) - just click an app, no F12 needed first.
REM Press F12 to OPEN the CLI overlay when you want it; the retrocore MCP is on
REM (--mcp). To boot straight into one app instead of the picker, open the overlay
REM (F12) and run e.g.
REM   machine.create commodorelcd --args "--app=basic"
REM (values: basic|menu|wordproc|terminal|monitor), then machine.run.
REM
REM --dap is intentionally NOT enabled here (combined with --machine it holds the
REM CPU paused at entry, so the CLCD would never boot). To debug:  start-clcd.bat --dap
REM ---------------------------------------------------------------------------
setlocal

REM --- Generate the startup script: nothing to mount, just run ---
set "SCRIPT=%TEMP%\start-clcd.cli"
echo machine.run> "%SCRIPT%"

echo.
echo [start-clcd] Booting the Commodore LCD to the BUILT IN APPLICATIONS picker.
echo [start-clcd] Left-click an app name to launch it (mouse/touch), or use the keyboard.
echo.
dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --machine commodorelcd --script "%SCRIPT%" --mcp %*
