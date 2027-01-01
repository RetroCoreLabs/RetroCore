<!-- AUTO-GENERATED: edit src/docs/dap-cpu-template.md and src/docs/dap-cpu-tails/Intel8080.md, then re-run pwsh src/eng/scripts/expand-dap-doc.ps1 -->
# Intel 8080 — DAP Debugger Support

> Per-CPU companion to the cross-CPU
> [DAP Integration Test Report](../../docs/DAP_Integration_Test_Report.md).
> The filename `DAP.md` is identical in every CPU package; only the CPU-specific
> tail (the last section) differs. This file is auto-generated from
> `src/docs/dap-cpu-template.md` plus
> `src/docs/dap-cpu-tails/Intel8080.md` — do not hand-edit.

## 1. TL;DR

`RetroCore.CPU.Intel8080` ships with a full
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
    subgraph "RetroCore.Machines.Generic8080"
        Sess --> M["Generic8080Machine : MachineBase"]
        M --> Cpu["Cpu8080 : CpuBase"]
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
Generic8080Machine machine = new Generic8080Machine();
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
    participant Cpu as Cpu8080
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

Latest Release-mode 1 M-instruction perf for `RetroCore.CPU.Intel8080` is in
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

This CPU has **40 DAP integration tests** under `tests/DapIntegration/`.
Each test emits a markdown report via the shared `DapTestReporter`; the
cross-CPU aggregator stitches them into
[`src/docs/DAP_Integration_Test_Report.md`](../../docs/DAP_Integration_Test_Report.md).

Run just this CPU's DAP tests:

```powershell
dotnet test src/CPU/RetroCore.CPU.Intel8080/tests/RetroCore.CPU.Intel8080.Tests.csproj `
            --filter Category=DapIntegration
```

Regenerate the aggregate report across all CPUs:

```powershell
pwsh src/eng/scripts/aggregate-dap-test-report.ps1
```

## 9. Intel 8080-specific notes

The Intel 8080 is the canonical first port in the new NuGet ecosystem and
the simplest DAP integration. Two areas where it differs from the others:

### 9.1 HLT instruction and StopMode

`HLT` (`$76`) sets `Registers.stopMode |= StopMode.WAIT` — the silicon
halts until an external interrupt wakes it up. The `Generic8080Machine`
run loop checks **both** stop sources every iteration:

```csharp
if (machine.Intel8080.Registers.stopMode.HasFlag(StopMode.WAIT)
    || machine.Cpu.StopMode != StopMode.NONE)
{
    EnterHalted();
    return executed;
}
```

The first bit is the silicon path (HLT, INTR-disabled wait); the second is
the debugger path (breakpoint, `EnterStopMode(PAUSED)`). A debugger sees
both as `stopped` events but with different `reason` fields.

### 9.2 Eight-bit IO port space

The 8080 has 256 dedicated IO ports addressed via `IN port` / `OUT port`.
The DAP `readMemory` / `writeMemory` requests target the memory space only —
to inspect or poke an IO port from the debugger, use `evaluate` with an
expression that calls `Bus.ReadIO(n)` / `Bus.WriteIO(n, v)`. The 8080's
`FlatRamBus` exposes the port scratch as `IOPorts[0..255]`.

### 9.3 Eight RST vectors + INTR opcode latch

`RST n` (`$C7 | (n << 3)` for `n=0..7`) is a one-byte CALL to address
`n * 8`. The vectors live at `$00, $08, $10, $18, $20, $28, $30, $38`
inside the program area itself (no separate vector table — the 8080
predates the 68K's `VBR`). On an interrupt acknowledge cycle the
peripheral places a single byte on the bus, typically `RST n` or
`CALL nnnn`; the CPU latches it into `INTR_Opcode` and executes it.
DAP tests verify that the call-stack tracker records the latched RST
as a synthetic CALL frame.

### 9.4 The DAP test fixtures

The 8080's DAP suite is the most comprehensive in the repo and serves
as the reference implementation for every subsequent CPU:

| File | What it pins |
|---|---|
| `Cpu8080DapIntegrationTests` | Basic CALL/RET, nested calls, RST |
| `Cpu8080DapStepOutTests` | One-shot BP at deepest tracker frame's returnPc |
| `Cpu8080DapStackMemoryTests` | Little-endian word push: low byte at lower address |
| `Cpu8080DapCorruptedReturnTests` | Tracker / silicon divergence pinning |
| `Cpu8080DapInterruptTests` | INTR vector latch, EI/DI semantics |
| `Cpu8080DapNestedInterruptTests` | Interrupt during interrupt |
| `Cpu8080DapMidAttachTests` | Debugger attaches AFTER machine.Run starts |
| `Cpu8080DapAttachDetachTests` | Clean attach / detach round-trip |
| `Cpu8080DapInvalidFlowTests` | Stack underflow, wraparound, jump-into-middle |
| `Cpu8080DapJmpIntoMiddleTests` | Tracker handles JMP that lands mid-function |
| `Cpu8080DapDisassembleResponseTests` | `disassemble` request returns correctly-sized instructions |
| `Cpu8080DapRunLoopBreakpointTests` | machine.Run honors BPs (regression coverage from a real GUI bug) |
| `Cpu8080DapAdversarialCompositionTests` | Corrupted-return-during-nested-unwind etc. |

This breadth is the model the other CPUs aim for — MC6809 and MC68000
have ported the high-value subset; Z80 and MOS 6502 have rough parity.

