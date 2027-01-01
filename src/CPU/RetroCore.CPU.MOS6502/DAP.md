<!-- AUTO-GENERATED: edit src/docs/dap-cpu-template.md and src/docs/dap-cpu-tails/MOS6502.md, then re-run pwsh src/eng/scripts/expand-dap-doc.ps1 -->
# MOS 6502 — DAP Debugger Support

> Per-CPU companion to the cross-CPU
> [DAP Integration Test Report](../../docs/DAP_Integration_Test_Report.md).
> The filename `DAP.md` is identical in every CPU package; only the CPU-specific
> tail (the last section) differs. This file is auto-generated from
> `src/docs/dap-cpu-template.md` plus
> `src/docs/dap-cpu-tails/MOS6502.md` — do not hand-edit.

## 1. TL;DR

`RetroCore.CPU.MOS6502` ships with a full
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
    subgraph "RetroCore.Machines.Generic6502"
        Sess --> M["Generic6502Machine : MachineBase"]
        M --> Cpu["CpuMOS6502 : CpuBase"]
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
Generic6502Machine machine = new Generic6502Machine();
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
    participant Cpu as CpuMOS6502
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

How a JSR, BRK instruction populates them:

```mermaid
flowchart TD
    Start["JSR, BRK executes"] --> A["callerPc := PPC<br/>(address of the opcode itself)"]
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

Latest Release-mode 1 M-instruction perf for `RetroCore.CPU.MOS6502` is in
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

This CPU has **39 DAP integration tests** under `tests/DapIntegration/`.
Each test emits a markdown report via the shared `DapTestReporter`; the
cross-CPU aggregator stitches them into
[`src/docs/DAP_Integration_Test_Report.md`](../../docs/DAP_Integration_Test_Report.md).

Run just this CPU's DAP tests:

```powershell
dotnet test src/CPU/RetroCore.CPU.MOS6502/tests/RetroCore.CPU.MOS6502.Tests.csproj `
            --filter Category=DapIntegration
```

Regenerate the aggregate report across all CPUs:

```powershell
pwsh src/eng/scripts/aggregate-dap-test-report.ps1
```

## 9. MOS 6502-specific notes

The MOS 6502 has the smallest register file in the suite (A, X, Y, P, SP,
PC) and the most idiosyncratic stack. Areas where it differs:

### 9.1 Page-1 stack with 8-bit SP

The stack lives at `$0100..$01FF` — exactly one page. The stack pointer
`SP` is 8-bit and is implicitly OR'd with `$0100` on every push / pull.
**The stack wraps on overflow / underflow** — there is no protection.
A program that pushes 257 times silently overwrites the bottom of the
stack with the top.

```mermaid
flowchart LR
    Push["PHA / PHP / JSR / IRQ"] --> Write["memory[0x0100 | SP] = value"]
    Write --> Dec["SP := (SP - 1) & 0xFF"]
    Pop["PLA / PLP / RTS / RTI"] --> Inc["SP := (SP + 1) & 0xFF"]
    Inc --> Read["value = memory[0x0100 | SP]"]
```

The DAP stack-underflow test pins this — pulling more than has been
pushed simply wraps `SP` around and reads garbage from page 1.

### 9.2 Three interrupt sources, three vectors

| Source | Vector | Triggers |
|---|---|---|
| NMI | `$FFFA / $FFFB` | Edge-triggered, ignores I flag |
| RESET | `$FFFC / $FFFD` | On power-on; not a normal interrupt |
| IRQ / BRK | `$FFFE / $FFFF` | Level-triggered; gated by I flag (except BRK which always fires) |

`BRK` and external `IRQ` **share the same vector**. The pushed
processor-status byte has the **B flag** set by `BRK` and clear by `IRQ`,
which is how the handler tells them apart. `RTI` is the matching return.
The DAP suite asserts:

- `IRQ` entry → tracker records frame with `B=0` in pushed P
- `BRK` entry → tracker records frame with `B=1` in pushed P
- Both unwind cleanly through `RTI`

### 9.3 JSR self-modifying stack quirk

The 6502 fetches `JSR`'s operand-low BEFORE the return-PC push, but
operand-high AFTER. If the push lands on the same address as the
operand-high byte (rare but real silicon behaviour), the target is
computed from the byte JUST pushed. RetroCore matches silicon byte-for-byte
— verified against the Tom Harte SingleStepTests/65x02 corpus
(10 000 cases per opcode, 256 opcodes, ~2.5 M assertions total).

### 9.4 SH-family undocumented opcodes

`SHA / SHX / SHY / TAS` (`$9F / $9E / $9C / $9B`) are undocumented 6502
opcodes that AND the source register with `(BASE_high + 1)` and write
to a page-crossed effective address. The page-cross corruption is
silicon-accurate in the emulator. Not relevant to DAP per se, but it
shows up in the disassembler — invalid opcodes that the disassembler
will still decode correctly so the IDE can show them as
`SHA $XXXX, Y` rather than `???`.

### 9.5 Two return semantics — RTS vs RTI

| Opcode | Pops | PC fixup |
|---|---|---|
| `RTS` | 2 bytes (PC) | Increment popped PC by 1 (matches JSR pushing PC-1) |
| `RTI` | 1 byte P + 2 bytes PC | No PC fixup (interrupt entry pushed actual return-PC) |

The tracker treats both as `OnReturn(toPc)`; the distinction matters only
for the silicon model.

### 9.6 DAP test fixtures

| File | Tests | Pins |
|---|---|---|
| `Cpu6502DapIntegrationTests` | 3 | JSR/RTS, nested 3-deep, tail-call via JMP |
| `Cpu6502DapStepOutTests` | 1 | stepOut to JSR's returnPc (DAP roundtrip) |
| `Cpu6502DapStackMemoryTests` | 1 | JSR pushes PC-1 / RTS adds 1 silicon validation |
| `Cpu6502DapCorruptedReturnTests` | 3 | Stack-low byte corruption redirects RTS; tracker-vs-silicon divergence; corrupted-return during nested unwind |
| `Cpu6502DapRunLoopBreakpointTests` | 4 | `machine.Run` honors verified BPs; multi-BP first-hit; resume after BP hit |
| `Cpu6502DapAttachDetachTests` | 3 | Attach during pending NMI; detach mid-frame; reattach to existing tracker |
| `Cpu6502DapMidAttachTests` | 1 | ADR 0001 pure-tracker limit — no fake history invented |
| `Cpu6502DapRecursionTests` | 1 | 4-deep recursion + DAP duplicate-frame rendering |
| `Cpu6502DapInterruptTests` | 2 | NMI vector dispatch; BRK pushes PC+1 past padding byte; **RTI-no-OnReturn gap documented** |
| `Cpu6502DapNestedInterruptTests` | 1 | NMI fires inside JSR; tracker depth 1→2→0 via forgiving OnReturn drain |
| `Cpu6502DapInvalidFlowTests` | 1 | RTS-without-JSR drifts gracefully |
| `Cpu6502DapJmpIntoMiddleTests` | 1 | JMP doesn't push a frame; DAP renders SUB+offset |
| `Cpu6502DapStackBoundaryTests` | 2 | SP=$01 wraps within page 1; TXS with low X keeps stack in page 1 (zero-page untouched) |
| `Cpu6502DapStackWrapTests` | 1 | PHA at SP=$00 wraps to SP=$FF within page 1 |
| `Cpu6502DapStaleBreakpointTests` | 2 | stepOut BP observable via ShouldBreak; stale BP after corrupted RTS pinned |
| `Cpu6502DapStepOutRobustnessTests` | 2 | NMI fires after stepOut armed (BP survives); self-modifying-return stales BP |
| `Cpu6502DapDisassembleResponseTests` | 1 | DAP `disassemble` advances by 1/2/3-byte opcode length, not per byte |
| `Cpu6502DapScopesVariablesTests` | 1 | A/X/Y/SP/PC/FLAGS + individual flag bits N/V/B/D/I/Z/C |
| `Cpu6502DapPartialSymbolsTests` | 3 | Stripped binary, partial map (one named), overlapping entries |
| `Cpu6502DapAdversarialCompositionTests` | 4 | Corrupted-return during nested unwind; 4× idempotent self-modifying loop; 3-deep corrupted recursion; NMI during corrupted unwind |

**Total: 38 DAP integration tests across 20 fixture files (matches the
Intel 8080 + MC68K reference parity).**

### 9.7 Documented 6502-specific debugger limits

#### RTI does not notify the tracker

The 6502's `ServiceRTI` handler pulls the status byte + PC from the stack
but **does not call `CallStack.OnReturn`**. Consequences pinned by the
fixtures:

- An NMI / BRK frame pushed on entry stays on the tracker after RTI; the
  leaked frame is drained only when a subsequent `RTS` observes a
  `toPc` that matches an enclosing frame's recorded `returnPc` (forgiving
  pop semantics in `CallStackTracker` per ADR 0003).
- Compare to the 8080 / Z80 / MC6809 paths which use a single `RET`-style
  return that the tracker observes; on those CPUs the IRQ entry pushes
  and the matching RET pops in the same code path.
- Migrating this to a future "RTI calls OnReturn" world would flip
  expectations in `Cpu6502DapInterruptTests`,
  `Cpu6502DapNestedInterruptTests`, and the NMI-during-corrupted-unwind
  case in `Cpu6502DapAdversarialCompositionTests`. Pinned explicitly so
  the regression direction is obvious.

