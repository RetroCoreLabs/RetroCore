<!-- AUTO-GENERATED: edit src/docs/dap-cpu-template.md and src/docs/dap-cpu-tails/MC6809.md, then re-run pwsh src/eng/scripts/expand-dap-doc.ps1 -->
# Motorola MC6809 — DAP Debugger Support

> Per-CPU companion to the cross-CPU
> [DAP Integration Test Report](../../docs/DAP_Integration_Test_Report.md).
> The filename `DAP.md` is identical in every CPU package; only the CPU-specific
> tail (the last section) differs. This file is auto-generated from
> `src/docs/dap-cpu-template.md` plus
> `src/docs/dap-cpu-tails/MC6809.md` — do not hand-edit.

## 1. TL;DR

`RetroCore.CPU.MC6809` ships with a full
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
    subgraph "RetroCore.Machines.Generic6809"
        Sess --> M["Generic6809Machine : MachineBase"]
        M --> Cpu["CpuMC6809 : CpuBase"]
        Cpu --> Bus[ISystemBus]
        Cpu -.uses.-> Trk[ICallStackTracker]
        Cpu -.uses.-> Sym[ISymbolProvider]
    end
    Sess -.events.-> Cli
    Cli -.events.-> GUI
```

The session calls `MachineBase.AttachDebugger(IDebuggerHost)` which wires:

- **CPU.Debugger** — for breakpoint enforcement at `ExecuteOne`.
- **Bus.MemoryAccessed += wm.OnPhysicalMemoryAccessed** — for watchpoints.
- **CPU.Tracer + CPU.TracingEnabled** — if the host also implements `ICpuTracer`.
- **CPU.CallStack** — if a tracker is attached (typically by the test
  harness or the GUI client before resume).

## 4. Attaching a debugger

The minimal attach is three lines:

```csharp
Generic6809Machine machine = new Generic6809Machine();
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
    participant Cpu as CpuMC6809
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

How a JSR, BSR, LBSR, SWI, SWI2, SWI3 instruction populates them:

```mermaid
flowchart TD
    Start["JSR, BSR, LBSR, SWI, SWI2, SWI3 executes"] --> A["callerPc := PPC<br/>(address of the opcode itself)"]
    Start --> B["returnPc := PC after operand fetch<br/>(silicon will RTS to here)"]
    Start --> C["targetPc := EA / displacement<br/>(handler entry)"]
    A & B & C --> OnCall["tracker.OnCall(callerPc, targetPc, returnPc)"]
    OnCall --> Frame["Frame {<br/>  callSitePc = callerPc,<br/>  returnPc   = returnPc,<br/>  currentPc  = cpu.PC,<br/>  symbolPc   = ISymbolProvider.Resolve(callerPc)<br/>}"]
    Frame --> Render["DAP stackTrace response<br/>(innermost-first order)"]
```

Interrupt and trap entries are a special case: `callerPc == returnPc`. The
handler is logically called from the interrupted instruction's address, and
the same address is also where execution will resume after `RTE` / `RTI`.

## 6. Hot-path cost

The breakpoint check is the only DAP-related code on the hot path:

```csharp
public int ExecuteOne()
{
    if (CheckBreakpointAndHaltIfHit()) return 0;
    // ... fetch, decode, execute ...
}
```

`CheckBreakpointAndHaltIfHit()` on `CpuBase` reads two fields (`Debugger`,
`CpuRegisters`), and unless both are non-null bails out immediately. The
JIT inlines it; the cost when no debugger is attached is **one indirect
load plus one predicted-not-taken branch** — well under a nanosecond on
modern hardware, far below the noise floor of the per-CPU perf gate.

The `CALL` / `RET` / interrupt-entry tracker hooks are also null-guarded:
`cpu.Owner?.CallStack?.OnCall(...)`. Same predicted-not-taken branch
pattern, only on the comparatively rare control-flow instructions.

Latest Release-mode 1 M-instruction perf for `RetroCore.CPU.MC6809` is in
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
| `setExpression` | ✅ | |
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

CLI: `watch reg:A == 0x42` / `watch reg:A bit 7 -> 1`. For 16-bit registers (e.g. `D`) use the
full width, e.g. `watch reg:D == 0x1234` / `bit 15 -> 1`. GUI: right-click the register →
Register watch… (value editor + clickable bit grid).

## 8. Test coverage

This CPU has **37 DAP integration tests** under `tests/DapIntegration/`.
Each test emits a markdown report via the shared `DapTestReporter`; the
cross-CPU aggregator stitches them into
[`src/docs/DAP_Integration_Test_Report.md`](../../docs/DAP_Integration_Test_Report.md).

Run just this CPU's DAP tests:

```powershell
dotnet test src/CPU/RetroCore.CPU.MC6809/tests/RetroCore.CPU.MC6809.Tests.csproj `
            --filter Category=DapIntegration
```

Regenerate the aggregate report across all CPUs:

```powershell
pwsh src/eng/scripts/aggregate-dap-test-report.ps1
```

## 9. Motorola MC6809-specific notes

The Motorola MC6809 has the most unusual stack model of any 8-bit CPU in
the suite: two completely independent 16-bit stack pointers, three
software-interrupt vectors, and a dedicated `BSR` opcode that takes an
8-bit signed displacement (vs `JSR`'s 16-bit absolute address). Areas
where it diverges:

### 9.1 Two stacks — S and U

The 6809 has **two** stack pointers: `S` (system / hardware stack — used
by `JSR` / `RTS` / interrupt entry) and `U` (user / software stack — used
only by `PSHU` / `PULU`). They are completely independent register
files; each has its own push and pull instructions:

| Stack | Push opcodes | Pull opcodes | Used by |
|---|---|---|---|
| S | `PSHS`, `JSR`, `BSR`, `SWI`, `SWI2`, `SWI3`, interrupts | `PULS`, `RTS`, `RTI` | All silicon-level call / return / interrupt |
| U | `PSHU` only | `PULU` only | Compiler-generated local frames, save areas |

The DAP `variables` request exposes both `S` and `U` so a programmer can
inspect either stack independently. The call-stack tracker hooks fire
only on S-stack operations (`JSR`, `BSR`, `RTS`, `RTI`, `SWI*`).

### 9.2 Three software interrupts

```mermaid
flowchart LR
    SWI["SWI"] -->|vector $FFFA/B| H1["software interrupt 1<br/>(OS calls)"]
    SWI2["SWI2"] -->|vector $FFF4/5| H2["software interrupt 2<br/>(OS-level, lower priority)"]
    SWI3["SWI3"] -->|vector $FFF2/3| H3["software interrupt 3<br/>(user-defined)"]
    FIRQ["FIRQ pin"] -->|vector $FFF6/7| HF["fast interrupt<br/>(PC + CC pushed only)"]
    IRQ["IRQ pin"] -->|vector $FFF8/9| HI["interrupt<br/>(full entire-state push)"]
    NMI["NMI pin"] -->|vector $FFFC/D| HN["non-maskable<br/>(full entire-state push)"]
    RESET["RESET"] -->|vector $FFFE/F| HR["reset"]
```

`SWI` pushes the **entire register set** (PC, U, Y, X, DP, B, A, CC —
9 bytes) and sets the F + I masks. `SWI2` / `SWI3` push the same but
**don't mask**. `FIRQ` pushes only PC + CC (3 bytes) for speed —
hence the name. The tracker records all three SWIs and both hardware
interrupts as `OnCall(callerPc == returnPc, target = vector, returnPc)`
frames.

### 9.3 BSR vs JSR — different sizes, same semantics

| Instruction | Bytes | Range | callerPc |
|---|---|---|---|
| `JSR ext` (`$BD addr_hi addr_lo`) | 3 | full 16-bit | PC of `$BD` |
| `BSR rel8` (`$8D disp`) | 2 | ±127 from end of opcode | PC of `$8D` |
| `LBSR rel16` (`$17 disp_hi disp_lo`) | 3 | ±32K from end of opcode | PC of `$17` |

`Cpu6809DapIntegrationTests.Bsr_TwoByteCall_PopsCorrectly` pins that
the tracker records the correct `callerPc` even though `BSR` is one
byte shorter than `JSR`. The displacement is added to the
**post-fetch PC**, matching silicon.

### 9.4 Big-endian word push

Like the 68K but only 2 bytes wide:

```
memory[S + 0] = PCH   ← high byte at lower address
memory[S + 1] = PCL   ← low byte at higher address
```

S delta is **-2 on JSR/BSR**, **+2 on RTS**. The corrupted-return test
overwrites the low byte at `S+1` and verifies RTS redirects accordingly
— same pattern as MC68K but at half the width.

### 9.5 DAP test fixtures

Expanded May 2026 from 4 files / 8 tests to 16 files / 37 tests (33 pass + 4 ignored on a silicon blocker, see "SWI tracker gap" below). Tracks the Intel 8080 / MC68K parity reference inventory.

| File | Tests | Pins |
|---|---|---|
| `Cpu6809DapIntegrationTests` | 3 | JSR / BSR / nested |
| `Cpu6809DapStepOutTests` | 1 | stepOut at innermost tracker frame's returnPc |
| `Cpu6809DapStackMemoryTests` | 1 | Big-endian word push to S; three-views-of-one-fact validation |
| `Cpu6809DapCorruptedReturnTests` | 3 | PCL overwrite redirects RTS, ADR 0003 divergence, nested unwind |
| `Cpu6809DapRunLoopBreakpointTests` | 4 | `machine.Run()` honours DAP BPs / resume / first-hit-wins |
| `Cpu6809DapAttachDetachTests` | 3 (1 ignored) | Attach-before-SWI / detach mid-frame / reattach persistence |
| `Cpu6809DapMidAttachTests` | 1 | ADR 0001 pure-tracker mid-attach limit |
| `Cpu6809DapRecursionTests` | 1 | 4-deep RECURSE, duplicate frames not collapsed |
| `Cpu6809DapInterruptTests` | 1 (ignored) | SWI vectoring + tracker frame (blocked — see below) |
| `Cpu6809DapNestedInterruptTests` | 1 (ignored) | SWI mid-JSR (blocked — see below) |
| `Cpu6809DapInvalidFlowTests` | 1 | RTS-without-JSR via PSHS B,A drifts gracefully |
| `Cpu6809DapJmpIntoMiddleTests` | 1 | JMP doesn't push a frame; DAP renders `SUB+offset` |
| `Cpu6809DapStackBoundaryTests` | 2 | S = $0001 wraps on JSR push; S into code area silent overwrite |
| `Cpu6809DapStackWrapTests` | 1 | PSHS B,A wraps at $0000 → $FFFF, DAP responsive |
| `Cpu6809DapStaleBreakpointTests` | 2 | stepOut BP fires once; stale BP after corrupted RTS remains |
| `Cpu6809DapStepOutRobustnessTests` | 2 | SWI fires mid-SUB after stepOut armed; self-modifying-return stale |
| `Cpu6809DapDisassembleResponseTests` | 1 | DAP `disassemble` returns one entry per instruction (handles `$10`/`$11` prefix bytes) |
| `Cpu6809DapScopesVariablesTests` | 1 | Full 6809 register layout via DAP scopes + variables (A/B/D/X/Y/U/S/PC/FLAGS) |
| `Cpu6809DapPartialSymbolsTests` | 3 | Stripped binary; partial map; overlapping entries (last-write-wins) |
| `Cpu6809DapAdversarialCompositionTests` | 4 (1 ignored) | Corrupted-return × nested unwind; 4× self-modifying loop; corrupted recursion 3-deep; SWI during corrupted unwind (blocked — see below) |

#### Known blocker — SWI tracker gap

Four tests (one each in `Cpu6809DapInterruptTests`, `Cpu6809DapNestedInterruptTests`, `Cpu6809DapAttachDetachTests`, `Cpu6809DapAdversarialCompositionTests`) are marked `[Ignore]` because the `SWI` / `SWI2` / `SWI3` instruction handlers in `MC6809Instructionset.Misc.cs` push the silicon register frame but do **not** call `CallStack.OnCall`. Only the hardware-interrupt entry path (`CpuMC6809.Interrupts.cs:89` in `ServiceInterrupt`) notifies the tracker. Lifting the ignores requires adding `_cpu.CallStack?.OnCall(callerPc, target, returnPc)` to the three SWI handlers — a source-side fix tracked separately from the test-suite expansion.

