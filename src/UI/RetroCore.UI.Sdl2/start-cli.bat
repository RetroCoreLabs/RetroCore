@echo off
REM ---------------------------------------------------------------------------
REM start-cli.bat
REM Builds (Release) and launches the retrocore-cli runner with the MCP server
REM and the DAP (Debug Adapter Protocol) server both enabled.
REM
REM Release build => fresh DLLs (avoids stale-DLL surprises).
REM --mcp  => exposes the retrocore/dap MCP tools.
REM --dap  => exposes the DAP debugger (default TCP port 4711).
REM ---------------------------------------------------------------------------

dotnet run -c Release --project "%~dp0..\RetroCore.Cli\RetroCore.Cli.csproj" -- --mcp --dap %*
