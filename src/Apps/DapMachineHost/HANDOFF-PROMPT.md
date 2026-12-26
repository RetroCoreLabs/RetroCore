# Continuation prompt — DAP + MCP demo

Copy-paste this to start the next session.

---

We're picking up the DAP-MCP integration demo from `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\HANDOFF.md`.

**State at handoff:**
- `DapMachineHost` builds clean and runs on Windows.
- libdap MCP server moved from WSL to Windows-native: `E:\Dev\Emulators\libdap\mcp-dap-server`, installed via `py -3.11 -m pip install -e .`, registered with `claude mcp add --scope user dap-debugger -- "C:\Users\ronny\AppData\Local\Programs\Python\Python311\python.exe" -m mcp_dap_server.server`. `claude mcp list` confirms `✓ Connected`.
- Windows port `4711` is reserved; use `14711` instead.
- Generic8080Machine got a true parameterless ctor for reflective instantiation.

**What I want next:**

1. Verify the new MCP `dap-debugger` tool surface is loaded in this session (the tool names start with `mcp__dap-debugger__`).
2. Start the headless host in a background task:
   ```powershell
   dotnet "E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\bin\Release\net9.0\dapmachine.dll" --machine generic8080 --dap=14711 --wait --no-banner
   ```
3. Drive it end-to-end via the MCP tools:
   - `debug_connect host=127.0.0.1 port=14711`
   - `debug_status`
   - `debug_threads`
   - `debug_stack_trace`
   - `debug_disassemble address=0x0000 count=10`
   - `debug_continue`, observe the 8080 ticking
   - `debug_pause`, then `debug_read_memory address=0x0000 count=64`
   - `debug_disconnect terminate=true`
4. Repeat with `--machine tiki100` and `--machine dragon32` to validate the catalogue surface.
5. Report anything that doesn't work — DAP responses that miss fields, MCP tools that error, machines that won't attach.

**Constraints (from CLAUDE.md):**
- No LINQ, no foreach, no `event Action`, no FluentAssertions, no Claude attribution in commits.
- Windows host — use PowerShell, never bare bash for drive changes.
- No standalone test programs — if I need a unit test, add it under the relevant `tests/` project.
- NEVER make assumptions — when in doubt, ASK.
- Always quote full file paths.

After the demo works, the next thing to tackle (still deferred) is **`CliIntegrationBootstrap.cs:201`** so `IMachineRunControl` flows into `MachineCommandModule`, letting the CLI's `machine.run` / `machine.pause` toggle the host alongside DAP.
