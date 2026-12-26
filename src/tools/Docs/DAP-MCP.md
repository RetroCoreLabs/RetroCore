# DAP / MCP Debug Server

RetroCore ships a Debug Adapter Protocol (DAP) server compatible with any DAP
client and with MCP-style auto-attach. The server is wire-compatible with the
`libdap` C reference (used by `nd100x`) including its address-space prefixes
and PIL suffix on memory references.

## Quick start

```
dotnet run --project E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli -- --dap --machine c64
```

- `--dap` binds a TCP listener on `localhost:4711` (the same default as
  `nd100x`).
- `--machine <id>` auto-runs `machine.create <id>` after startup.
- When both are present the machine is held at entry until the connected
  IDE issues its first `continue` — same pattern as nd100x's
  `--debugger` + `stopAtEntry`.

Other forms:

```
dotnet run --project ...\retrocore-cli                          # plain CLI, no DAP
dotnet run --project ...\retrocore-cli -- --dap=4712            # custom port
dotnet run --project ...\retrocore-cli -- --dap                 # listener up, no machine
dotnet run --project ...\retrocore-cli -- --machine c64         # auto-machine, no debugger
```

## Connect from an MCP / DAP client

Any DAP-aware client speaks TCP on the bound port:

```
initialize  →  capabilities response, then `initialized` event
launch      →  `process` event, `stopped/entry` event (if WaitForClient)
configurationDone
setInstructionBreakpoints / setDataBreakpoints / ...
continue    →  CPU resumes
```

`localhost:4711` is the conventional connection string. Multiple clients may
connect concurrently; events broadcast to all.

## Lifecycle commands (interactive CLI)

| Command | Behaviour |
|---|---|
| `machine.create <id>` | Instantiate + attach, auto-tick OFF (machine paused at entry). |
| `machine.start <id>` | Same as create, then auto-tick ON (machine runs immediately). |
| `machine.run` | Resume the auto-tick. |
| `machine.pause` | Stop the auto-tick. CPU state preserved. |
| `machine.stop` | Detach. |
| `dap.start [--port N]` | Bind TCP listener mid-session (alternative to the `--dap` flag). |
| `dap.stop` | Tear down transports. The listener also persists across `machine.switch`/`machine.stop` — only `dap.stop` releases the port. |
| `dap.status` | Show attach state + bound port. |

## Command coverage vs nd100x / libdap

| DAP request | Status | Notes |
|---|---|---|
| `initialize` | full | Emits `initialized`. |
| `launch` | full | Emits `process`; emits `stopped/entry` when WaitForClient. |
| `attach` | full | Same as launch for in-proc model. |
| `disconnect` | full | Emits `thread/exited`, `exited`, `terminated`. |
| `terminate` | full | |
| `restart` | full | Calls `machine.Reset()`, clears breakpoints + call stack. |
| `configurationDone` | full | |
| `cancel` | full | |
| `threads` | full | Single thread, id 1. |
| `continue` | full | Raises RunRequested → host auto-tick on. |
| `pause` | full | Raises PauseRequested → host auto-tick off. |
| `next` / `stepIn` / `stepOut` | full | Single unified handler emits `stopped/step`. |
| `stepBack` / `reverseContinue` | rejected | Forward-only emulator — returns `success:false`, **never supported**. Use `setCpuTracing` + `getCpuTraceRing` to inspect execution history. |
| `setInstructionBreakpoints` | full | Per-change `breakpoint` events. |
| `setBreakpoints` (source-line) | stub | Needs ISymbolProvider — see "Deferred". |
| `setFunctionBreakpoints` | stub | Same as above. |
| `setExceptionBreakpoints` | full | One filter advertised: `cpu` (covers CRASHED/HALT). Toggle suppresses `Exception` stop events. |
| `setDataBreakpoints` | full | Physical + virtual; supports `phys:`/`ispace:`/`dspace:`/`@N` prefixes. |
| `dataBreakpointInfo` | full | |
| `stackTrace` | full | Top frame from `LastFaultingPC`, lower frames from call-stack tracker. |
| `scopes` | full | Single "Registers" scope (varRef=1). |
| `variables` | full | Register-name enumeration via `RegistersBase`. |
| `setVariable` | full | Reflection-based register write. |
| `evaluate` | full | Minimal evaluator: register names + hex literals. |
| `readMemory` | full | Base64-encoded bus reads. |
| `writeMemory` | full | Base64-decoded bus writes. |
| `disassemble` | full | Uses `cpu.DebuggerDisassembler` when present (8080/8086/Z80/MC6809/MOS6502/RV32I); falls back to `.db` byte stub for CPUs without one (MC68K, SPARC today). |
| `modules` | stub | Empty until Phase D (ISymbolProvider). |
| `loadedSources` | stub | Empty until Phase D (ISymbolProvider). |
| `source` | stub | Returns empty content until Phase D. |
| `exceptionInfo` | full | Reports `LastStopReason`. |
| `symbolList` (libdap-ext) | stub | Deferred to Phase D. |
| `setCpuTracing` (RetroCore-ext) | full | Enable/disable tracing, (re-)allocate the ring buffer, set/clear the single-PC filter. Echoes the applied `pcFilter`. MCP tool: `debug_set_cpu_tracing`. |
| `getCpuTraceRing` (RetroCore-ext) | full | Oldest-first snapshot of the last N retired instructions (`pc`/`opCode`/`opCodeName`/`text`). The supported substitute for reverse stepping. MCP tool: `debug_get_cpu_trace_ring`. |
| `consoleEnable` / `consoleWrite` (libdap-ext) | stub | Pending console standard. |
| `WAIT_FOR_DEBUGGER` / `RELEASE_DEBUGGER` / `CHECK_CPU_EVENTS` | **never wired** | libdap-internal mutex/poll wrappers, never serialised on the JSON wire. Don't appear in libdap's `command_strings[]`. The .NET event-driven model replaces them with `OnStopModeChanged` and the run/pause-requested events. |

## Emitted events

`initialized`, `process`, `stopped`, `continued`, `breakpoint`, `output`,
`thread` (started / exited), `exited`, `terminated`. Standard wire reasons.

## libdap protocol extensions — parity

Memory-reference prefixes and PIL suffix recognised on every memory-bearing
request (`readMemory`, `writeMemory`, `setDataBreakpoints`,
`dataBreakpointInfo`, disassembly): `phys:`, `ispace:`, `dspace:`, `virt:`,
plus single-letter forms `P:`, `I:`, `D:`, `V:`. Trailing `@N` selects PIL
0–15 for ND-100 multi-PIL machines (use `-1` to mean "current PIL"). Format
matches the libdap implementation byte-for-byte.

## Architecture

- **Wire types**: `RetroCore.Debugger.Dap.Protocol` — pure C#,
  no P/Invoke, no libdap wrapper.
- **Server + transports**: `RetroCore.Debugger.Dap.Server` —
  TCP, stdio, named pipe, Unix domain socket, in-process. Default port
  4711.
- **CLI control**: `RetroCore.Debugger.Dap.Cli` —
  `dap.start` / `dap.stop` / `dap.status`.
- **Shared autostart**: `DapAutoStartHelper.Start(session, port, waitForClient)`
  — single entry point both the `dap.start` command and the `--dap`
  process-startup flag route through.
- **Host integration**: A `DapDebugSession` emits two delegate events the
  host wires to its own run-control gate:
  - `RunRequested` — fires on DAP `continue`. Host sets auto-tick ON.
  - `PauseRequested` — fires on DAP `pause` or when WaitForClient is set at
    attach time. Host sets auto-tick OFF.

## Deferred work

- **`consoleEnable` / `consoleWrite`** — held pending a project-wide console
  standard. Will hook into `ConnectionManager` / `ICharacterDevice` when
  ready.
- **Phase D (`ISymbolProvider`)** — in flight. Waves D1–D4 + D9a
  (tracer integration + perf baseline) shipped 2026-05-18. Remaining
  waves D5–D8 wire the readers (ND-100 PCC stabs / a.out / linker map),
  the machine integration, and the DAP handler fills. See
  [`src/docs/RetroCore.Debugger.TODO.md`](../../RetroCoreLabs.Debugger.TODO.md)
  for the current pickup point. Until D5–D7 land,
  `setBreakpoints`, `setFunctionBreakpoints`, `symbolList`, and
  `source` content for source-bearing machines remain stubs;
  `breakpointLocations` + `gotoTargets` come with D7. Design at
  [`src/docs/symbol-provider.md`](../../docs/symbol-provider.md).

## `source` request behaviour (OQ-4 resolution)

Per the DAP spec, a client sends the `source` request only when it needs
content it doesn't already have locally — typically when a
`StackFrame.source` has `sourceReference != 0` (synthetic / in-memory
source) or the IDE's filesystem-search policy fails to locate the file
by `path`. Our `HandleSource` correctly handles both cases:

1. The provider's `TryGetSourceContent` is asked first — returns content
   for synthetic sources (e.g. ROM-resident BASIC, in-memory disasm
   buffers).
2. On null, the DAP server falls through to the file-system + `sourcePaths`
   search (same fallback shape as
   [`libdap/dap_server_cmds.c`](https://github.com/RetroCoreLabs/libdap/blob/main/libdap/src/dap_server_cmds.c) lines 3776–3805).

This means the design holds regardless of whether VS Code prefers
`path` or `sourceReference`. The Wave D9a verification gate is closed by
inspection of the
[DAP spec](https://microsoft.github.io/debug-adapter-protocol/specification#Requests_Source)
plus the round-trip test in `DapDebugSession.Tests` covering both
request shapes.

## Not implemented by design

The three libdap-internal synchronisation commands are intentionally **not**
wired into the .NET server. Research confirmed they're never serialised on
the JSON wire (they don't appear in libdap's `command_strings[]` array, and
`find_command_type()` would return `DAP_CMD_INVALID` for them). They're
internal mutex wrappers libdap calls around every real client command, plus
an event-poll the libdap server-loop fires itself. The .NET event-driven
model already covers their job through `OnStopModeChanged` + the
RunRequested / PauseRequested delegate events.
