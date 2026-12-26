# CPU Execution Tracing (trace ring buffer)

Full path: `E:\Dev\Repos\Ronny\RetroCore\src\tools\Docs\CPU-Tracing.md`

Every RetroCore CPU can record the **last N retired instructions** into a circular
ring buffer. After a breakpoint or crash, a debugger / DAP client reads the ring
back to see exactly how execution reached the current point. This is the
**supported substitute for reverse execution** — RetroCore is forward-only and
`stepBack` / `reverseContinue` are never supported.

---

## 1. What it is

- A fixed-capacity circular buffer of `ExecutionTrace` entries living on `CpuBase`.
- Populated by the bound `ICpuTracer` (a `DisassemblyTracer` per CPU) on each
  retired instruction, then routed to up to three sinks: the ring buffer, an
  optional continuous trace **file**, and the `Opcodes`-level **logger**.
- Off by default and **zero-cost when off**: the per-instruction path checks a
  single `TraceActive` flag (`Tracer != null && TracingEnabled`) before doing any
  work.

## 2. Architecture (`RetroCore.CPU.Base`)

`CpuBase` (`src/CpuBase.cs`) owns the trace infrastructure:

| Member | Role |
|---|---|
| `Tracer` (field) / `TracingEnabled` (field) | Bind a tracer + master on/off switch. `TraceActive` folds both into one check. |
| `EnableTraceRingBuffer(int capacity)` / `DisableTraceRingBuffer()` | Allocate / release the ring. |
| `TraceRingBufferEnabled` / `TraceRingBufferCapacity` | Ring state. |
| `TracePcFilter` (`uint?`) | Single-PC filter — see §5. |
| `GetTraceRingSnapshot(int maxEntries)` | Oldest-first snapshot (cold path; allocates a list). |
| `PrintTraceRingBuffer(int maxEntries)` | Dump the ring to the logger. |
| `SetTraceHeader(string)` / `TraceHeader` | Per-CPU column-layout header line. |
| `TotalInstructionsExecuted` | Monotonic retired-instruction counter. |
| `EnableTraceFile(path)` / `DisableTraceFile()` | Optional continuous file sink. |

Flow per instruction (`TraceInstruction` → `EmitTraceLine`):

1. Fast gate: `Tracer == null || !TracingEnabled` → return.
2. **PC filter** gate: if `TracePcFilter` is set and `evt.Pc` ≠ it → return
   (skips the tracer entirely, so the filter covers every sink).
3. Tracer formats the line into a reusable `StringBuilder` (After stage).
4. `EmitTraceLine` writes the line to logger/file/ring. The ring slot is filled
   with `Pc`, `OpCode`, `Text`, and `OpCodeName` (from
   `DebuggerDisassembler.GetMnemonicOnly(pc)`, empty when the CPU has no
   disassembler).

`ExecutionTrace` (`src/ExecutionTrace.cs`) fields: `Pc`, `OpCode`,
`OpCodeName` (bare mnemonic, e.g. `MVI`, `LDA`, `MOVE.L`), `Text`
(full pre-formatted line).

## 3. DAP surface (RetroCore-custom commands)

Handled in `DapDebugSession` (`RetroCore.Debugger.Dap.Server`).

### `setCpuTracing`
Request `{ enabled?, ringCapacity?, pcFilter? }` →
Response `{ enabled, ringEnabled, ringCapacity, pcFilter }`.

- `enabled` omitted → leave master switch unchanged.
- `ringCapacity` omitted → leave ring unchanged; `0` → disable; `>0` → (re-)allocate.
- `pcFilter` omitted/null → **clear** the filter; the response echoes the value
  actually applied.

### `getCpuTraceRing`
Request `{ maxEntries? }` (0/omitted = all retained) →
Response `{ header, ringCapacity, totalInstructionsExecuted, entries[] }`, where
each entry is `{ pc, opCode, opCodeName, text }`, oldest-first.

## 4. MCP surface

The `dap-debugger` MCP server (`E:\Dev\Emulators\libdap\mcp-dap-server`) exposes
thin forwarders:

| MCP tool | DAP command | Args |
|---|---|---|
| `debug_set_cpu_tracing` | `setCpuTracing` | `enabled`, `ring_capacity`, `pc_filter` |
| `debug_get_cpu_trace_ring` | `getCpuTraceRing` | `max_entries` |

Worked example:

```
debug_set_cpu_tracing(enabled=true, ring_capacity=256)   # arm a 256-entry ring
# ... run to a breakpoint or crash ...
debug_get_cpu_trace_ring(max_entries=0)                  # last up-to-256 instructions
```

Returns entries like:

```json
{ "pc": 4096, "opCode": 62, "opCodeName": "MVI", "text": "1000  3E  MVI A,#$05  A=00 ..." }
```

## 5. `pcFilter` semantics

- Single-PC equality. When set, only the instruction fetched at that exact PC is
  traced; every other instruction is skipped *before* the tracer runs, so the
  filter applies uniformly to the logger, the file, and the ring (and also saves
  the tracer's formatting cost).
- Omitting / nulling `pcFilter` on any `setCpuTracing` call clears it — mirroring
  the legacy CLI's `trace on <pc>` (set) vs `trace on` (clear) behaviour.
- Zero cost when null: a branch-predicted `HasValue` check on the hot path.

## 6. Limits — why there is no reverse execution

The ring stores **formatted output plus cheap fields** (`Pc` / `OpCode` /
`OpCodeName` / `Text`) — **not** full per-instruction CPU-state snapshots. It can
show you the history but cannot rewind it. True reverse execution would require
recording (and replaying) complete machine state per instruction, which RetroCore
does not do and does not plan to. Consequently:

- `supportsStepBack` is advertised as `false`.
- `stepBack` / `reverseContinue` are rejected with an explicit, permanent
  "never supported — use the trace ring" message.
- There is no `debug_step_back` MCP tool.

## 7. See also

- `src\tools\Docs\DAP-MCP.md` — full DAP request/MCP tool matrix.
- `retrocore-dap-mcp` skill — driving the MCP from an LLM.
- `DOCS\DAP_Extensions_Needed.md` — design history of the custom commands.
