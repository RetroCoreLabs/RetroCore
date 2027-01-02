<!-- AUTO-GENERATED: edit src/docs/dap-cpu-template.md and src/docs/dap-cpu-tails/Z80.md, then re-run pwsh src/eng/scripts/expand-dap-doc.ps1 -->
# Zilog Z80 — DAP Debugger Support

> Per-CPU companion to the cross-CPU
> [DAP Integration Test Report](../../docs/DAP_Integration_Test_Report.md).
> The filename `DAP.md` is identical in every CPU package; only the CPU-specific
> tail (the last section) differs. This file is auto-generated from
> `src/docs/dap-cpu-template.md` plus
> `src/docs/dap-cpu-tails/Z80.md` — do not hand-edit.

## 1. TL;DR

`RetroCore.CPU.Z80` ships with a full
[Debug Adapter Protocol](https://microsoft.github.io/debug-adapter-protocol/)
surface so any DAP-speaking client (VS Code, JetBrains, a custom GUI, the
in-process test harness) can attach, set breakpoints, step, inspect registers
and memory, view a symbolic call stack, and disassemble live code. When no
debugger is attached the CPU runs with zero hot-path overhead.

| Capability | Status |
|---|---|
| Instruction breakpoints | ✅ |
| Step in / over / out / next | ✅ |
| Stack trace (innermost-first) | ✅ |
| Variables (bit-width-aware registers + flags) | ✅ |
| Memory read / write | ✅ |
| Watchpoints (physical) | ✅ |
| Symbol resolution | ✅ |
| Disassembly | ✅ |
| Call-stack tracker (`CALL` / `RET` / interrupt entry) | ✅ |
| Step-back / reverse-continue | ❌ (rejected — silicon, no time travel) |

## 2. What is DAP?

The **Debug Adapter Protocol** is Microsoft's JSON-RPC wire format that sits
between an IDE (the "client") and a language- or platform-specific debugger
(the "adapter"). It's how VS Code talks to gdb, lldb, node, Python, Go, and
~everything else. By implementing the protocol once in
`RetroCore.Debugger.Dap.Server`, every RetroCore CPU
automatically becomes debuggable from any DAP client without writing a
per-IDE plug-in.

Three RetroCore concepts that pair with DAP:

- **`ICallStackTracker`** — an event-sourced stack. Every `CALL` / `JSR` /
  `BSR` notifies it via `OnCall(callerPc, targetPc, returnPc)`; every
  `RET` / `RTS` / `RTE` notifies via `OnReturn(toPc)`. The tracker is
  what the DAP `stackTrace` request reads.
- **`ISymbolProvider`** — nearest-preceding address-to-name lookup. Lets
  the DAP UI render `MAIN+0x12` instead of raw `$F012`.
- **`Frame quadruple` (ADR 0002)** — every frame the DAP renders is
  defined by exactly four PC values; picking the wrong one is the bug
  class the integration tests pin against (see §5).

## 3. Architecture

```mermaid
graph LR
    subgraph "Out of process"
        GUI[DAP GUI client<br/>VS Code / custom]
    end
    GUI -->|JSON over TCP or stdio| Tx[Transport<br/>TCP / InProcess]
    Tx --> Cli[DapClient]
    Cli --> Sess[DapDebugSession]
    subgraph "RetroCore.Machines.GenericZ80"
        Sess --> M["GenericZ80Machine : MachineBase"]
        M --> Cpu["CpuZ80 : CpuBase"]
        Cpu --> Bus[ISystemBus]
        Cpu -.uses.-> Trk[ICallStackTracker]
        Cpu -.uses.-> Sym[ISymbolProvider]
    end
    Sess -.events.-> Cli
    Cli -.events.-> GUI
```

The session calls `MachineBase.AttachDebugger(IDebuggerHost)` which wires:

- **CPU.Debugger** — for breakpoint enforcement at `ExecuteOne`.
- **Bus.MemoryAccessed** — for watchpoints on a physical address. The session
  listens only while there is such a watchpoint.
- **CPU.Tracer + CPU.TracingEnabled** — if the host also implements `ICpuTracer`.
- **CPU.CallStack** — if the host also implements `ICallStackTracker`, as
  `DapDebugSession` does.

## 4. Attaching a debugger

The minimal attach is three lines:

```csharp
GenericZ80Machine machine = new GenericZ80Machine();
DapDebugSession session = new DapDebugSession();
session.Attach(machine);

// For an out-of-process client (VS Code), open a TCP listener:
session.StartTcp(port: 4711);

// For unit tests, use the in-process transport — no socket needed:
//   InProcessTransport tx = new InProcessTransport(session);
//   DapClient client = new DapClient(tx);
//   tx.Open();
```

The DAP handshake that follows:

```mermaid
sequenceDiagram
    autonumber
    participant GUI
    participant Client as DapClient
    participant Session as DapDebugSession
    participant Cpu as CpuZ80
    GUI->>Client: initialize
    Client->>Session: initialize
    Session-->>Client: capabilities
    Client-->>GUI: initialized event
    GUI->>Client: launch / attach
    GUI->>Client: setBreakpoints(addresses)
    Client->>Session: setBreakpoints
    Session->>Cpu: Debugger.AddBreakpoint(pc)
    GUI->>Client: configurationDone
    GUI->>Client: continue
    loop machine.Run()
        Cpu->>Cpu: ExecuteOne()
        Note over Cpu: CheckBreakpointAndHaltIfHit()
        alt PC matches a BP
            Cpu->>Cpu: EnterStopMode(PAUSED)
            Cpu->>Session: OnStopModeChanged
            Session-->>Client: stopped event
            Client-->>GUI: stopped (reason: breakpoint)
        end
    end
```

## 5. Frame quadruple contract (ADR 0002)

Every DAP-renderable frame is defined by **four** PC values. Each surface in
the IDE reads from exactly one — picking the wrong one is the bug class the
integration tests pin against. The full ADR lives at
[`src/docs/adr/0002-dap-frame-semantics.md`](../../docs/adr/0002-dap-frame-semantics.md).

| Field | Meaning | Read by |
|---|---|---|
| `callSitePc` | PC of the `CALL` / `JSR` / `BSR` opcode that pushed this frame. Recorded by `tracker.OnCall` as `callerPc`. | Frame `Name` + `InstructionPointerReference` for frames `i > 0`; IDE source-view cursor. |
| `returnPc` | Where silicon will resume on `RET` / `RTS` / `RTE`. Recorded by `tracker.OnCall` as `returnPc`. | Step-out target (one-shot BP at deepest frame's `returnPc`). **Never** populates `Name`. |
| `currentPc` | Live `cpu.CpuRegisters.PC` right now. | Frame `Name` + `InstructionPointerReference` for frame 0 (innermost) only. |
| `symbolPc` | The address whose symbol name renders — derived from `callSitePc` (or `currentPc` for frame 0) via `ISymbolProvider.TryResolveAddress` (nearest-preceding match). | Formatter — renders `SYMBOL`, `SYMBOL+0xN`, or hex fallback. |

How a CALL, RST n instruction populates them:

```mermaid
flowchart TD
    Start["CALL, RST n executes"] --> A["callerPc := PPC<br/>(address of the opcode itself)"]
    Start --> B["returnPc := PC after operand fetch<br/>(silicon will RTS to here)"]
    Start --> C["targetPc := EA / displacement<br/>(handler entry)"]
    A & B & C --> OnCall["tracker.OnCall(callerPc, targetPc, returnPc)"]
    OnCall --> Frame["Frame {<br/>  callSitePc = callerPc,<br/>  returnPc   = returnPc,<br/>  currentPc  = cpu.PC,<br/>  symbolPc   = ISymbolProvider.Resolve(callerPc)<br/>}"]
    Frame --> Render["DAP stackTrace response<br/>(innermost-first order)"]
```

Hardware interrupt entries are a special case: `callerPc == returnPc`. The
handler is logically called from the interrupted instruction's address, and
the same address is also where execution will resume after `RTE` / `RTI`.

## 6. Hot-path cost

The breakpoint check comes first in each instruction:

```csharp
public int ExecuteOne()
{
    if (CheckBreakpointAndHaltIfHit()) return 0;
    // ... fetch, decode, execute ...
}
```

`CheckBreakpointAndHaltIfHit()` on `CpuBase` tests one field. It is zero
while nothing outside the CPU looks at each instruction: no breakpoint, no
register watch, no trace, no client that wants the recent addresses. The
debugger is asked only when it is not zero.

The `CALL` / `RET` / interrupt-entry tracker hooks are also null-guarded:
`CallStack?.OnCall(...)`. Same predicted-not-taken branch
pattern, only on the comparatively rare control-flow instructions.

Latest Release-mode 1 M-instruction perf for `RetroCore.CPU.Z80` is in
`perf/perf-history.jsonl`. Always well above the absolute floor of
1 M instr/sec.

## 7. Supported DAP commands

| Command | Status | Notes |
|---|---|---|
| `initialize` | ✅ | Returns capabilities including `supportsInstructionBreakpoints`, `supportsDisassembleRequest`, `supportsReadMemoryRequest`, `supportsWriteMemoryRequest`, `supportsSetVariable`. |
| `launch` | ✅ | |
| `attach` | ✅ | Attaches to a running session — see [`src/docs/DAP_GUI_Client_Spec.md`](../../docs/DAP_GUI_Client_Spec.md). |
| `setBreakpoints` | ✅ | Source-line and instruction-address. |
| `setInstructionBreakpoints` | ✅ | |
| `dataBreakpointInfo` / `setDataBreakpoints` | ✅ | CPU register watches (`reg:NAME` dataId + optional condition); memory watchpoints where the bus raises access events. See §7.1. |
| `continue` | ✅ | |
| `next` (step over) | ✅ | |
| `stepIn` | ✅ | |
| `stepOut` | ✅ | Installs a one-shot BP at the deepest tracker frame's `returnPc`. |
| `pause` | ✅ | |
| `threads` | ✅ | Single thread, id `1`. |
| `stackTrace` | ✅ | Innermost-first, populated from `ICallStackTracker`. |
| `scopes` | ✅ | `Registers`, `Memory`. |
| `variables` | ✅ | Register width inferred from `[Register(BitWidth = N)]`. Hidden scratch fields filtered. |
| `setVariable` | ✅ | Emits `invalidated` event so the UI repaints. |
| `readMemory` | ✅ | |
| `writeMemory` | ✅ | Emits `memory` event so watchers refresh. |
| `disassemble` | ✅ | Uses `DisassemblerBase.Disassemble(start, end)`; instruction length derived from adjacent dictionary keys, not 1-byte stepping. |
| `evaluate` | ✅ | Hex / decimal / register names. |
| `goto` | ✅ | Emits `stopped` event with `reason: "goto"`. |
| `setExpression` | ❌ | Rejected with `success: false`. Use `setVariable` for a register, `writeMemory` for memory. |
| `restart` | ✅ | Reset + re-launch. |
| `terminate` | ✅ | Stops the run loop but keeps the listener open. |
| `disconnect` | ✅ | Detach, optionally also terminate. |
| `stepBack` | ❌ | Rejected with `success: false` — forward-only emulator, **never supported**. Use `setCpuTracing` + `getCpuTraceRing` for execution history. |
| `reverseContinue` | ❌ | Same — never supported. |

### 7.1 Register watchpoints (break on register change / value / bit)

Break when a CPU register changes, matches a value, or has a specific bit flip. This is
provided by `CpuBase` for every CPU — no per-CPU code. A register watch rides on the standard
data-breakpoint flow (registers are DAP variables):

1. `dataBreakpointInfo` with the register `Name` (e.g. `A`) → the server returns a `reg:A` dataId.
2. `setDataBreakpoints` with that dataId and an optional `condition`.

The condition is parsed server-side (single source of truth). Grammar:

| Condition | Meaning |
|---|---|
| *(empty)* | break on any change to the register |
| `== 0x42` | break when the value equals (also `!=`, `<`, `>`, `<=`, `>=`) |
| `& 0xF0 == 0x40` | masked value match |
| `bit 7 -> 1` | break when bit 7 goes 0→1 (also `set`) |
| `bit 7 -> 0` | break when bit 7 goes 1→0 (also `clear`) |
| `bit 7 changed` | break on either edge of bit 7 |

Value-match fires on the edge into the matching state; the baseline is primed when the watch is
armed. Sampling is at the instruction boundary in `CpuBase.CheckBreakpointAndHaltIfHit` — when no
register watch is armed it costs a single predicted-false bool test, so the no-debugger hot path
is unchanged. Firing emits a `stopped` event with reason `dataBreakpoint` and the armed watch id.

CLI: `watch reg:A == 0x42` / `watch reg:A bit 7 -> 1`. GUI: right-click the register →
Register watch… (value editor + clickable bit grid).

## 8. Test coverage

This CPU has **36 DAP integration tests** under `tests/DapIntegration/`.
Each test emits a markdown report via the shared `DapTestReporter`; the
cross-CPU aggregator stitches them into
[`src/docs/DAP_Integration_Test_Report.md`](../../docs/DAP_Integration_Test_Report.md).

Run just this CPU's DAP tests:

```powershell
dotnet test src/CPU/RetroCore.CPU.Z80/tests/RetroCore.CPU.Z80.Tests.csproj `
            --filter Category=DapIntegration
```

Regenerate the aggregate report across all CPUs:

```powershell
pwsh src/eng/scripts/aggregate-dap-test-report.ps1
```

## 9. Zilog Z80-specific notes

The Zilog Z80 is an 8080 super-set with a richer interrupt model and a
shadow register file. Areas where it diverges from the 8080:

### 9.1 Three interrupt modes (IM 0 / IM 1 / IM 2)

| Mode | What happens on `INT` |
|---|---|
| IM 0 | Reads one byte from the data bus (just like 8080) — typically `RST n` or `CALL nnnn` |
| IM 1 | Fixed `RST $38` — vector at `$0038` |
| IM 2 | Reads one byte, combines with the `I` register to form `(I << 8) | byte`, then indirects through that address for the vector |

The DAP `variables` view exposes `IM`, `IFF1`, `IFF2`, and `I` so the
mode is visible. The call-stack tracker records every IM-N entry as
a CALL frame with `callerPc == returnPc` (the interrupted instruction's
address).

### 9.2 NMI at $0066

The Z80 also has a non-maskable interrupt with a fixed vector at `$0066`.
Unlike `INT`, `NMI` ignores `IFF1` / `IFF2` and **always** fires.
`RETN` (not `RETI`) is the matching return.

```mermaid
flowchart LR
    INT["INT pin asserted"] -->|IFF1=1| Resolve{"IM mode"}
    INT -.->|IFF1=0| Ignore["ignored"]
    Resolve -->|IM 0| Bus["read opcode from data bus"]
    Resolve -->|IM 1| Fix["jump to $0038"]
    Resolve -->|IM 2| Vec["jump to *((I << 8) | byte)"]
    NMI["NMI pin asserted"] --> Always["push PC, jump to $0066<br/>(IFF1/IFF2 ignored)"]
```

### 9.3 Shadow register set + EXX / EX AF,AF'

The Z80 has a parallel set of A, F, B, C, D, E, H, L registers
(`A'`, `F'`, ...). `EXX` swaps `BC/DE/HL` with `BC'/DE'/HL'`; `EX AF,AF'`
swaps `AF` with `AF'`. The DAP `variables` request exposes both sets
under separate register groups (`Main`, `Shadow`) so a developer can
inspect what was saved in the shadow set without manual register
arithmetic.

### 9.4 DD / FD / ED / CB prefix tables

The Z80 dispatches through four prefix bytes:

| Prefix | Selects | Notes |
|---|---|---|
| `$CB` | bit / rotate / shift ops on `H/L/(HL)/A/B/C/D/E` | One operand byte after the prefix |
| `$DD` | IX-relative addressing (replaces `HL` with `IX+d`) | Followed by a base op |
| `$FD` | IY-relative addressing (replaces `HL` with `IY+d`) | Same shape as DD |
| `$ED` | Extended ops (block-move, IO, IM-set, RETN/RETI) | |

The disassembler walks all four tables; `disassemble` returns
correctly-sized instructions regardless of prefix chain length.

### 9.5 DAP test fixtures

Full parity with the 8080 reference (37 fixtures); Z80-specific deltas use
NMI ($0066) in place of the 8080's TRAP and exercise the ED-prefix `RETI`
return path.

| File | Tests | Pins |
|---|---|---|
| `CpuZ80DapIntegrationTests` | 3 | CALL/RET basic + nested + ED-prefix RETI |
| `CpuZ80DapStepOutTests` | 1 | stepOut at innermost tracker frame |
| `CpuZ80DapStackMemoryTests` | 1 | Little-endian word push, SP delta, tracker depth lockstep |
| `CpuZ80DapStackBoundaryTests` | 2 | SP=$0001 wrap on CALL; SP into code segment overwrite |
| `CpuZ80DapStackWrapTests` | 1 | 16-bit SP wrap on PUSH past $0000 |
| `CpuZ80DapCorruptedReturnTests` | 2 | Self-modifying return — ADR 0003 divergence |
| `CpuZ80DapAdversarialCompositionTests` | 4 | Corrupted nested unwind; 4× self-modifying loop; NMI during corrupted unwind; 3-deep corrupted recursion |
| `CpuZ80DapAttachDetachTests` | 3 | Pre-pending NMI + post-attach service; detach mid-frame; reattach + tracker persistence |
| `CpuZ80DapMidAttachTests` | 1 | ADR 0001 pure-tracker limit — mid-attach sees current PC only |
| `CpuZ80DapRecursionTests` | 1 | 4-deep recursion, depth grows linearly, DAP shows duplicate RECURSE frames |
| `CpuZ80DapInvalidFlowTests` | 1 | RET-without-CALL via PUSH HL — tracker drifts gracefully |
| `CpuZ80DapJmpIntoMiddleTests` | 1 | JP $C3 into mid-SUB — tracker stays empty, DAP renders SYMBOL+offset |
| `CpuZ80DapNestedInterruptTests` | 1 | NMI fires mid-CALL — tracker depth grows 1→2→1→0 with RETN |
| `CpuZ80DapStaleBreakpointTests` | 2 | stepOut BP fires on hit; stale BP remains after corrupted-RET divergence |
| `CpuZ80DapStepOutRobustnessTests` | 2 | NMI fires after stepOut armed; self-modifying-return makes stepOut target stale |
| `CpuZ80DapDisassembleResponseTests` | 1 | DAP disassemble — one entry per instruction (covers main + ED prefix) |
| `CpuZ80DapScopesVariablesTests` | 1 | DAP scopes + variables — main-bank register layout on the wire |
| `CpuZ80DapPartialSymbolsTests` | 3 | Stripped binary; partial map (only SUB1 named); overlapping entries last-write-wins |
| `CpuZ80DapRunLoopBreakpointTests` | 3 | `machine.Run` honours single + multiple BPs + resume past hit BP |
| `CpuZ80DapCpmDiagnosticTests` | n/a | zexall / zexdoc full instruction exerciser (Explicit category, runs out-of-band) |

**Total: 34 DAP-integration tests** (was 16 before the 2026-05-29 parity port).

**Intentional gap vs 8080**: the 8080's `RunLoop_WithNoBreakpoints_RunsThroughToHalt`
test asserts the machine's `Run()` loop returns when the CPU silicon raises
`StopMode.WAIT` via HLT. The Z80's `GenericZ80Machine.Run()` checks only
`_cpu.StopMode` (CpuBase debugger path) and does not consult
`_cpu.Registers.StopMode` (silicon WAIT/HLT path) — so the silicon-driven
exit variant is intentionally omitted on Z80. The 3 BP-related run-loop
tests cover the actual regression target (Run honours BPs). If the Z80 Run
loop is later extended to bail on silicon WAIT, add the missing 4th test.

