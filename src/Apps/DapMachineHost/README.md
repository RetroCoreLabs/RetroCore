# DapMachineHost

> See [`src/machine-run.md`](../../machine-run.md) for the full inventory of machine-launch entry points, and the `src/Makefile` for `make dap-host` / `make dap-<id>` shortcuts.

Headless DAP target for end-to-end testing — same machine + DAP
surface as `retrocore-cli`, no SDL window. Drivable from any DAP
client (VS Code, the in-repo `DapClient`, a Python script using
`debugpy`, a future MCP-DAP bridge).

## Quick recipes

```powershell
# Start a CP/M machine with a DAP listener on the default port (4711).
# The machine starts ticking immediately.
dotnet run --project src\Apps\DapMachineHost -- --machine cpm80 --dap

# Pause at entry until the IDE issues continue. Pairs --dap with --wait
# so VS Code (or any DAP client) can attach, set breakpoints, and step
# from the very first instruction. Mirrors nd100x's --debugger flag
# behaviour.
dotnet run --project src\Apps\DapMachineHost -- --machine tiki100 --dap=14711 --wait

# One-shot — list the catalogue and exit (no machine instantiated).
dotnet run --project src\Apps\DapMachineHost -- --eval "machine.list" --no-banner

# Replay a CLI script, then drop into the REPL.
dotnet run --project src\Apps\DapMachineHost -- --script my-session.txt
```

## What's wired

- **DAP TCP listener** — `dap.start [--port N]` / `dap.stop` /
  `dap.status` available at the `cli>` prompt. Auto-binds with
  `--dap[=PORT]` at startup. Auto-attaches to the current/next
  attached machine via the standard `DapCommandModule` wiring.
- **Machine catalogue** — `machine.list` shows everything compiled
  into the host. Add more via `--machines-path <dir>` (DLLs
  scanned for `[Machine]`-decorated classes).
- **REPL** — stdin/stdout. `exit` to leave. `Ctrl+C` shuts down
  cleanly (CPU thread joined, DAP transports torn down).
- **CPU worker thread** — ticks the attached machine continuously.
  DAP `continue` / `pause` requests toggle the worker via the
  session's `RunRequested` / `PauseRequested` delegate events.

## Flags

| Flag | Effect |
|---|---|
| `--machine <id>` | Auto-create a machine from the catalogue. |
| `--dll <path>` | Auto-create a machine from a DLL (bypasses catalogue). |
| `--dap[=PORT]` | Bind a DAP TCP listener (default port 4711). |
| `--wait` | Hold the machine at entry until DAP `continue`. Requires `--dap` and `--machine`/`--dll`. |
| `--eval <cmd>` | Run one CLI command. Repeatable. |
| `--script <file>` | Run commands from a file (blank lines + `#`/`;` comments skipped), then REPL. |
| `--machines-path <dir>` | Extra catalogue scan directory. Repeatable. |
| `--no-banner` | Suppress the startup banner. |
| `--help`, `-h` | Show usage. |

## Connecting from a DAP client

The listener binds on `127.0.0.1` and speaks DAP-over-TCP with
Content-Length framing. Any DAP client points at the port:

**VS Code** — minimal `.vscode/launch.json`:

```json
{
  "version": "0.2.0",
  "configurations": [
    {
      "name": "Attach to DapMachineHost",
      "type": "node",
      "request": "attach",
      "address": "127.0.0.1",
      "port": 4711
    }
  ]
}
```

**.NET in-repo** — `RetroCore.Debugger.Dap.Client`:

```csharp
using TcpTransport tr = new TcpTransport("127.0.0.1", 4711);
using DapClient client = new DapClient(tr);
tr.Open();
client.Initialize("my-client");
client.Launch(stopOnEntry: false);
// ... set instruction breakpoints, step, read memory, etc.
```

**Python** — `debugpy.adapter` or any `dap-python` library.

## Catalogue (built in today)

| Id | Family | Description |
|---|---|---|
| `cpm80` | 8080 | Digital Research CP/M 2.2 — interactive console emulator. |
| `generic8080` | 8080 | Bare-bones harness for Intel 8080 instruction validation. |
| `tiki100` | Z80 | Tiki Data TIKI-100 home computer (Norwegian, 1984). |
| `dragon32` | MC6809 | Dragon Data Dragon 32 (1982). |
| `dragon64` | MC6809 | Dragon Data Dragon 64 (1983). |

Drop machine DLLs alongside `dapmachine.dll` or pass
`--machines-path <dir>` to widen the catalogue.

## Known limitations

- **`machine.run` / `machine.pause` CLI commands are no-ops here.**
  `CliIntegrationBootstrap` pre-registers `MachineCommandModule`
  with the 2-arg ctor (no `IMachineRunControl`), so those commands
  log a status line but don't toggle the worker thread. The DAP
  delegate events (`continue` / `pause`) DO toggle correctly. A
  bootstrap fix to inject `IMachineRunControl` from `ExtraServices`
  is tracked in
  [`src/docs/RetroCore.Debugger.TODO.md`](../../RetroCoreLabs.Debugger.TODO.md).
- **No GUI, no console-output capture yet.** Machines that print to
  a framebuffer or serial port emit through their own channels; this
  host doesn't yet pipe those to stdout. Hook up via the
  `consoleEnable`/`consoleWrite` DAP extensions once the
  console-architecture Wave 2 lands.

## Cross-references

- DAP server design + lifecycle:
  [`src/tools/Docs/DAP-MCP.md`](../Docs/DAP-MCP.md).
- Phase D plan + status:
  [`src/docs/RetroCore.Debugger.TODO.md`](../../RetroCoreLabs.Debugger.TODO.md).
- Console architecture (Phase D-adjacent):
  [`src/Core/RetroCore.Abstractions/src/docs/console-architecture.md`](../../RetroCore.Abstractions/src/docs/console-architecture.md).
