# DAP Protocol Extensions — gaps surfaced by the legacy-CLI port

This document tracks every debugger feature the legacy `DebugCommands.*` CLI
(at `E:\Dev\Repos\Ronny\RetroCore\Emulated.Debugger\`) exposes today but the
NuGet `Dap.Protocol` / `Dap.Server` pair does not yet cover.

Golden rule: CLI / UI clients never reach past DAP into CPU or Machine code.
If DAP can't express something, we extend DAP. This file is the running
proposal list the legacy-CLI port raised — review and approve in batches.

Status legend:

- **✅ Shipped** — implemented alongside the DAP-routed `DebugCommandModule`
  port. Part of task #9.
- **🟡 Proposed** — identified gap. Design sketched below. Waiting on approval.
- **🔴 Known latent bug** — DAP server code today accesses CPU state in a way
  that races with the main CPU loop. Not new; called out here because the
  new `DebugCommandModule` will exercise it harder.

---

## ✅ Shipped in task #9

### `listInstructionBreakpoints`

- Wire name: `listInstructionBreakpoints`
- Arguments: empty
- Response body:
  ```csharp
  public class ListInstructionBreakpointsResponseBody
  {
      public List<Breakpoint> Breakpoints { get; set; }
  }
  ```
- Rationale: DAP's `setInstructionBreakpoints` has replace-semantics and no
  counterpart `get`. Without this, `break.list` / `break.set` have to rely on
  a client-side mirror that drifts the moment another DAP client (e.g. VS Code
  over TCP) attaches to the same session.
- Server behaviour: reads `DapBreakpointTable.Snapshot()` and packs each
  entry into a `Protocol.Types.Breakpoint` with `Id` + `InstructionReference`.

### `listDataBreakpoints`

- Wire name: `listDataBreakpoints`
- Arguments: empty
- Response body: list of `Breakpoint` (reuse). Access type + physical/virtual
  packed into `Breakpoint.Message` as human-readable text — the standard
  `Breakpoint` type has no typed fields for watchpoint metadata.
- Rationale: same as instruction breakpoints — watchpoints are authoritative
  in the server, clients need to query.
- Server behaviour: enumerates `_watchpoints` and emits one `Breakpoint` per
  entry.

### `setCpuTracing`

- Wire name: `setCpuTracing`
- Arguments:
  ```csharp
  public class SetCpuTracingRequest
  {
      public bool? Enabled { get; set; }        // null = don't touch
      public int? RingCapacity { get; set; }    // null = keep; 0 = disable; >0 = (re-)allocate
      public uint? PcFilter { get; set; }       // applied: null/omitted = clear filter
  }
  ```
- Response body:
  ```csharp
  public class SetCpuTracingResponseBody
  {
      public bool Enabled { get; set; }
      public bool RingEnabled { get; set; }
      public int RingCapacity { get; set; }
      public uint? PcFilter { get; set; }       // echoes the value actually applied
  }
  ```
- Rationale: legacy CLI's `trace on` / `trace off` / `trace on <pc>` need a
  first-class DAP control. Before this, every adapter would have had to
  reach through `session.Machine.Cpu.TracingEnabled` — exactly the bypass the
  design forbids.
- Server behaviour: flips `CpuBase.TracingEnabled` / calls
  `EnableTraceRingBuffer` / `DisableTraceRingBuffer` / sets `CpuBase.TracePcFilter`.
  **PC-filter is now applied** (see ✅ below) — `TraceInstruction` skips any
  instruction whose PC ≠ the filter, across all sinks (logger/file/ring).

### `getCpuTraceRing`

- Wire name: `getCpuTraceRing`
- Arguments: `{ MaxEntries: int? }` (0 / null = all retained entries).
- Response body:
  ```csharp
  public class GetCpuTraceRingResponseBody
  {
      public string Header { get; set; }       // per-CPU column-layout line
      public int RingCapacity { get; set; }
      public ulong TotalInstructionsExecuted { get; set; }
      public List<TraceRingEntry> Entries { get; set; }
  }
  ```
- Server behaviour: calls the new `CpuBase.GetTraceRingSnapshot(int)` method
  (also added in task #9) which returns an oldest-first
  `IReadOnlyList<ExecutionTrace>`.

---

## 🟡 Proposed — needs approval before implementation

### ✅ `setCpuTracing.pcFilter` — apply the filter — **SHIPPED**

- Implemented: `CpuBase.TracePcFilter` (`uint?`) is checked at the top of
  `TraceInstruction`; non-matching instructions are skipped before the tracer
  runs, so the filter applies to every sink (logger / file / ring) and also
  saves the tracer's formatting cost. Zero-cost when null (branch-predicted
  `HasValue`). `HandleSetCpuTracing` sets it from `args.PcFilter` (omitted/null
  clears it, matching legacy `trace on <pc>` / `trace on`) and the response
  echoes the applied value. Covered by `CpuTracerTests` + `CpuTracingHandlerTests`.

### Disassembler-provider hook

- What's missing: today `HandleDisassemble` emits `.db 0xNN` byte records
  because the generic server has no disassembler. The handler's comment
  already says "adapters with a real disassembler override."
- Proposed shape: new interface `IDapDisassemblerProvider` with
  `bool TryDisassemble(uint addr, int count, out List<DisassembledInstruction> result)`.
  Concrete `MachineBase` subclasses (or the machine itself) register one
  with `DapDebugSession.SetDisassemblerProvider(...)`. `HandleDisassemble`
  consults it first, falls back to the byte record when null.
- Impact: Dap.Server + one new interface in Dap.Abstractions. Zero changes
  to existing clients.

### Watchpoint stop-event wiring

- What's missing: `OnPhysicalMemoryAccessed` / `OnVirtualMemoryAccessed` in
  `DapDebugSession` are stubs — watchpoints register but never fire a
  `stopped` event.
- Proposed fix: the `_watchpoints` table is already built; these two
  methods just need to iterate it, match address + access type, and
  `EmitEvent(Stopped, reason=DataBreakpoint)` when a match fires.
- Impact: server-internal. No wire change.

### Real single-step semantics

- What's missing: `HandleStep` (line 607 of `DapDebugSession.cs`) doesn't
  actually execute one instruction. It just clears stop mode and emits a
  stopped event. The hosted CPU loop is supposed to catch the stopped
  event and re-pause — which works for interactive runs but not for a
  deterministic `step N instructions`.
- Proposed shape: two options —
  1. Extend `StepInRequest` with an optional `stepCount` field; server
     calls `machine.Run(stepCount)` then pauses. Spec-compliant
     (unknown fields ignored by clients that don't know them).
  2. New `custom/runInstructions` command with `{ count: int }`. Cleaner
     semantically but adds another command name.
- Recommendation: option 1 — minimal surface change.

### Host-local-to-DAP bridge for MMU-mapped reads

- What's missing: legacy `M!` / `MP` commands read ND100-style
  MMU-translated virtual addresses. DAP `readMemory` only knows physical.
- Proposed shape: new `custom/readVirtualMemory` command with
  `{ virtualAddress, count, processContext? }`. Only ND100-aware adapters
  implement; others return "Command not supported".
- Impact: ND100-specific — defer until ND100 is on the NuGet side.

### Conditional / hit-count breakpoint evaluation

- What's missing: `InstructionBreakpoint.Condition` and
  `HitCondition` are already in the wire schema; the server records them
  but never evaluates — every breakpoint fires unconditionally.
- Proposed fix: the breakpoint evaluator runs alongside the `ShouldBreak`
  check. Conditional breakpoints invoke the same expression evaluator as
  `evaluate`, so adapters with a real evaluator get them for free.
- Impact: server-internal.

### Speed / turbo control

- What's missing: legacy `turbo on/off` / `speed <hz>` commands.
  `CpuBase.ClockSpeed` exists; no DAP verb to set it.
- Proposed: `custom/setClockSpeed` with `{ hz: uint }`. `0` means unthrottled.
- Impact: one command, trivial handler.

### Assembler (`A` / `ASM`)

- What's missing: legacy has a line-assembler. DAP has no command type.
- Proposed shape: `custom/assemble` with `{ address: uint, source: string }`
  returning `{ bytes: base64, length: int }`. Separate per-CPU assemblers
  plug in via a new `IDapAssemblerProvider` interface alongside the
  disassembler provider.
- Impact: significant — need an assembler per CPU family. Defer.

### Host-local log.* commands through DAP?

- What's missing: not really a gap. `log on/off`, `log level`, `log dest`
  toggle RetroCore's global `Logger` — a host-process concern, not a CPU
  concern. Already shipped as local commands in `DebugCommandModule`.
- No DAP extension required.

---

## 🔴 Known latent concurrency bug (discovered during the port)

### DAP dispatch races with the CPU loop

- Observation: `DapDebugSession.SendRequest` does not take a lock. Its
  dispatch handlers call `m.Cpu.ClearStopMode()`, `m.Bus.ReadMemory(addr)`,
  and read `CpuRegisters` directly. When a TCP DAP client sends a request
  while the CPU thread is running, these reads/writes race.
- Impact today: TCP transport is the only affected path because the
  in-proc CLI marshalled its requests onto the CPU thread via
  `GuardedHandler` + `RequiresMachineThread = true`. DAP-over-TCP clients
  (VS Code) would see intermittent wrong register values / torn memory
  reads during live execution.
- Proposed fix: take a pause-lock in `SendRequest` — suspend the CPU's
  main-loop tick before dispatching, resume after. Or marshal the dispatch
  onto the CPU's own thread (same pattern as `InvokeOnMachineThread`).
- Priority: BEFORE we enable VS Code-over-TCP debugging or the Avalonia
  host runs the CPU on a separate thread from the UI.

---

## Out-of-scope — defer to machine-specific ports

These live in the legacy ND / PDP / SIMH code. They'll become DAP
extensions when those machines arrive on the NuGet side:

- `DebugCommands.ND.cs` — ND100 process table, MMU visualisation, SINTRAN
  calls.
- `DebugCommands.PDP.cs` — PDP-11 VAX/UNIBUS probes.
- `DebugCommands.SimhSync.cs` — SIMH state mirroring.
- `DebugCommands.Mon.cs` — TPE-MON / SINTRAN monitor introspection.
- `DebugCommands.DebugStepperND100.cs` — ND100-specific stepping behaviour.

No DAP extension needed here — each of these would live in a
machine-specific DAP-extension pack (`Dap.Extensions.ND100`, etc.) added
alongside the machine's NuGet port.
