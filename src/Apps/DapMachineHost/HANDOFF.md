# DAP + MCP Demo — Handoff

**Date:** 2026-05-19
**Owner:** Ronny Hansen
**Goal:** Drive the `DapMachineHost` from Claude Code via the `dap-debugger` MCP server end-to-end against a running RetroCore machine.

---

## Where we got to

### ✓ Done

1. **DapMachineHost** built and verified
   - Path: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\`
   - Built DLL: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\bin\Release\net9.0\dapmachine.dll`
   - Smoke run: `--machine generic8080 --dap=14711 --wait --no-banner` listens on `localhost:14711`, paused at entry.

2. **Generic8080Machine parameterless ctor**
   - File: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Generic\RetroCore.Machines.Generic8080\src\Generic8080Machine.cs`
   - Reflective `Activator.CreateInstance(Type)` now works (default-param ctor wasn't enough).

3. **libdap MCP server — migrated WSL → Windows native**
   - Removed: `wsl -- bash -c "cd /home/ronny/repos/libdap/mcp-dap-server && python3 -m mcp_dap_server.server"`
   - Installed: `py -3.11 -m pip install -e E:\Dev\Emulators\libdap\mcp-dap-server`
   - Registered: `claude mcp add --scope user dap-debugger -- "C:\Users\ronny\AppData\Local\Programs\Python\Python311\python.exe" -m mcp_dap_server.server`
   - **Verified:** `claude mcp list` → `dap-debugger: ✓ Connected`
   - **Why:** WSL `127.0.0.1` is a separate loopback from Windows. DAP server binds to `IPAddress.Loopback` (`src\Debugger\RetroCore.Debugger.Dap.Server\src\DapDebugSession.cs:185`), so the WSL-hosted client could not reach Windows port 14711.

### ✗ Blocked / Not yet done

- **End-to-end MCP DAP test against a running machine** — the new Windows-native MCP server is registered, but the *current* Claude Code session still has the deferred `mcp__dap-debugger__*` tool definitions bound to the old (uninstalled) WSL instance. Need to restart the Claude Code session so the new server's tool surface is loaded.
- Default DAP port `4711` is **reserved by Windows** on this host. Use `14711` (or any other free high port) instead. See `HostArgs.cs:39` for where the default is set.

---

## Files touched in this session (no commits yet beyond previously-committed state)

- Verified existing state of: `DapMachineHost.csproj`, `HeadlessRunControl.cs`, `HostArgs.cs`, `Generic8080Machine.cs`.
- No source edits made in this session (only MCP registration, builds, and a background run).

---

## Open follow-ups carried from prior sessions

1. `CliIntegrationBootstrap.cs:201` hardcodes the 2-arg `MachineCommandModule` ctor. Inject `IMachineRunControl` so `machine.run`/`machine.pause`/`machine.create` can toggle `HeadlessRunControl`. Currently external control flows only through DAP `RunRequested`/`PauseRequested` delegates.
2. DapMachineHost subprocess integration test in `Dap.Server.Tests` (spawn the host, drive it via in-proc DAP client, assert state).
3. MC68K + SPARC `DebuggerDisassembler` override (Phase D8 — deprioritized per "i don't need symbols right now").
4. Phase D continuation: Waves D5–D9b (ND-100 PCC pipeline readers, machine integration, DAP handler stubs, per-CPU disassembler decoration, ND-100 tracer test). All deferred.

---

## Quick-reference recipes

### Start the host (paused at entry, waiting for DAP client)

```powershell
dotnet "E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\bin\Release\net9.0\dapmachine.dll" `
    --machine generic8080 --dap=14711 --wait --no-banner
```

Other validated machine IDs in this host's catalogue:
- `generic8080` — minimal 8080 + flat 64 KB RAM (smoke test)
- `cpm80` — CP/M runner (real CP/M software boots, Zork I–III verified historically)
- `tiki100` — Z80 home computer
- `dragon32` / `dragon64` — Motorola 6809 home computer

### Connect via MCP (after restarting Claude Code)

```
mcp__dap-debugger__debug_connect host=127.0.0.1 port=14711
mcp__dap-debugger__debug_status
mcp__dap-debugger__debug_threads
mcp__dap-debugger__debug_stack_trace
mcp__dap-debugger__debug_disassemble address=0x0000 count=10
mcp__dap-debugger__debug_continue
mcp__dap-debugger__debug_disconnect terminate=true
```

### Verify MCP registration

```powershell
claude mcp list
```
Expected line: `dap-debugger: C:\Users\ronny\AppData\Local\Programs\Python\Python311\python.exe -m mcp_dap_server.server - ✓ Connected`

---

## Next session — first three actions

1. **Restart Claude Code session** so MCP tools rebind to the Windows-native `dap-debugger` server.
2. **Start** the DapMachineHost recipe above in a separate PowerShell window (or as a background task).
3. **Call** `mcp__dap-debugger__debug_connect host=127.0.0.1 port=14711` and verify a successful initialize/attach handshake. Then exercise `status` / `threads` / `stack_trace` / `disassemble` / `continue` / `disconnect`.

If `debug_connect` still fails with connection-refused after a session restart, check that the host is actually listening: `Test-NetConnection 127.0.0.1 -Port 14711` in PowerShell.

---

## Doc paths (full)

- This handoff: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\HANDOFF.md`
- Continuation prompt: `E:\Dev\Repos\Ronny\RetroCore\src\Apps\DapMachineHost\HANDOFF-PROMPT.md`
- DAP-MCP design doc: `E:\Dev\Repos\Ronny\RetroCore\src\tools\Docs\DAP-MCP.md`
- Debugger phased plan: `E:\Dev\Repos\Ronny\RetroCore\src\docs\RetroCore.Debugger.TODO.md`
- Symbol-provider design (deferred Phase D): `E:\Dev\Repos\Ronny\RetroCore\src\docs\symbol-provider.md`
