<!-- AUTO-GENERATED: edit src/docs/dap-cpu-template.md and src/docs/dap-cpu-tails/MC68K.md, then re-run pwsh src/eng/scripts/expand-dap-doc.ps1 -->
# Motorola MC68000 — DAP Debugger Support

> Per-CPU companion to the cross-CPU
> [DAP Integration Test Report](../../DOCS/DAP_Integration_Test_Report.md).
> The filename `DAP.md` is identical in every CPU package; only the CPU-specific
> tail (the last section) differs. This file is auto-generated from
> `src/docs/dap-cpu-template.md` plus
> `src/docs/dap-cpu-tails/MC68K.md` — do not hand-edit.

## 1. TL;DR

`RetroCore.CPU.MC68K` ships with a full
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
    subgraph "RetroCore.Machines.Generic68K"
        Sess --> M["Generic68KMachine : MachineBase"]
        M --> Cpu["MC68KCpu : CpuBase"]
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
Generic68KMachine machine = new Generic68KMachine();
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
    participant Cpu as MC68KCpu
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
[`src/docs/adr/0002-dap-frame-semantics.md`](src/docs/adr/0002-dap-frame-semantics.md).

| Field | Meaning | Read by |
|---|---|---|
| `callSitePc` | PC of the `CALL` / `JSR` / `BSR` opcode that pushed this frame. Recorded by `tracker.OnCall` as `callerPc`. | Frame `Name` + `InstructionPointerReference` for frames `i > 0`; IDE source-view cursor. |
| `returnPc` | Where silicon will resume on `RET` / `RTS` / `RTE`. Recorded by `tracker.OnCall` as `returnPc`. | Step-out target (one-shot BP at deepest frame's `returnPc`). **Never** populates `Name`. |
| `currentPc` | Live `cpu.CpuRegisters.PC` right now. | Frame `Name` + `InstructionPointerReference` for frame 0 (innermost) only. |
| `symbolPc` | The address whose symbol name renders — derived from `callSitePc` (or `currentPc` for frame 0) via `ISymbolProvider.TryResolveAddress` (nearest-preceding match). | Formatter — renders `SYMBOL`, `SYMBOL+0xN`, or hex fallback. |

How a JSR, BSR.B/W/L, TRAP #n, A-line, F-line instruction populates them:

```mermaid
flowchart TD
    Start["JSR, BSR.B/W/L, TRAP #n, A-line, F-line executes"] --> A["callerPc := PPC<br/>(address of the opcode itself)"]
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

Latest Release-mode 1 M-instruction perf for `RetroCore.CPU.MC68K` is in
`perf/perf-history.jsonl`. Always well above the absolute floor of
1 M instr/sec.

## 7. Supported DAP commands

| Command | Status | Notes |
|---|---|---|
| `initialize` | ✅ | Returns capabilities including `supportsInstructionBreakpoints`, `supportsDisassembleRequest`, `supportsReadMemoryRequest`, `supportsWriteMemoryRequest`, `supportsSetVariable`. |
| `launch` | ✅ | |
| `attach` | ✅ | Attaches to a running session — see [`DOCS/DAP_GUI_Client_Spec.md`](../../DOCS/DAP_GUI_Client_Spec.md). |
| `setBreakpoints` | ✅ | Source-line and instruction-address. |
| `setInstructionBreakpoints` | ✅ | |
| `dataBreakpointInfo` / `setDataBreakpoints` | ✅ | Memory watchpoints (physical) **and** CPU register watches (`reg:NAME` dataId + optional condition). See §7.1. |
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

Break when a CPU register changes, matches a value, or has a specific bit flip. A register
watch is delivered through the standard data-breakpoint flow (registers are DAP variables):

1. `dataBreakpointInfo` with the register `Name` (e.g. `USP`) → the server returns a
   `reg:USP` dataId.
2. `setDataBreakpoints` with that dataId and an optional `condition` string.

The condition is parsed **server-side** (single source of truth — CLI and GUI clients just
pass the string through). Grammar:

| Condition | Meaning |
|---|---|
| *(empty)* | break on any change to the register |
| `== 0x50000204` | break when the value equals (also `!=`, `<`, `>`, `<=`, `>=`) |
| `& 0xFF == 0x42` | masked value match |
| `bit 27 -> 1` | break when bit 27 goes 0→1 (also `set`) |
| `bit 27 -> 0` | break when bit 27 goes 1→0 (also `clear`) |
| `bit 27 changed` | break on either edge of bit 27 (also bare `bit 27`) |

Semantics: value-match fires on the **edge into** the matching state (it won't re-fire while
the condition stays true); the baseline is primed when the watch is armed, so a change on the
very first executed instruction is caught. Sampling happens at the instruction boundary inside
`CpuBase.CheckBreakpointAndHaltIfHit` — when no register watch is armed it costs a single
predicted-false bool test, so the no-debugger hot path is unchanged. Firing emits a `stopped`
event with reason `dataBreakpoint` carrying the armed watch id.

Example (the original motivating case — break when `USP` becomes `0x50000204`):

```
USP == 0x50000204      # via the GUI "Break when value…" or CLI: watch reg:USP == 0x50000204
USP bit 27 -> 1        # via the GUI "Break on bit…" or CLI: watch reg:USP bit 27 -> 1
```

## 8. Test coverage

This CPU has **38 DAP integration tests** under `tests/DapIntegration/`.
Each test emits a markdown report via the shared `DapTestReporter`; the
cross-CPU aggregator stitches them into
[`DOCS/DAP_Integration_Test_Report.md`](../../DOCS/DAP_Integration_Test_Report.md).

Run just this CPU's DAP tests:

```powershell
dotnet test src/CPU/RetroCore.CPU.MC68K/tests/RetroCore.CPU.MC68K.Tests.csproj `
            --filter Category=DapIntegration
```

Regenerate the aggregate report across all CPUs:

```powershell
pwsh src/eng/scripts/aggregate-dap-test-report.ps1
```

## 9. Motorola MC68000-specific notes

The MC68000 has the richest exception model of any CPU in the suite — every
test pin in `tests/DapIntegration/` captures a place where 68K behaviour
diverges from the 8-bit cores. The four areas that matter:

### 9.1 Supervisor vs user stack

`A7` is not a real register. It resolves at access time to one of three
physical stack pointers depending on the mode bits in SR:

| Mode | Resolves to | When |
|---|---|---|
| Supervisor, M=0 | `SSP` (Interrupt Stack Pointer / Master-disabled SSP) | After reset, on most machines |
| Supervisor, M=1 | `MSP` (Master Stack Pointer) | 68020+ master mode, kernel context |
| User | `USP` | While `S=0` |

`JSR` / `RTS` and trap entries push to whichever of these `A7` currently
points to. The DAP `variables` request exposes all three (USP, SSP, MSP)
as separate entries so you can see the divergence directly. The
`StackMemory` test (`Cpu68KDapStackMemoryTests`) reads from `Registers.SSP`
because the harness boots in supervisor mode.

### 9.2 32-bit big-endian return-PC push

JSR pushes a full 32-bit longword (not a word like 8080/Z80, not a
2-byte word like 6502/6809), big-endian:

```
memory[SP + 0] = (PC >> 24) & 0xFF   ← high byte at lowest address
memory[SP + 1] = (PC >> 16) & 0xFF
memory[SP + 2] = (PC >>  8) & 0xFF
memory[SP + 3] = (PC      ) & 0xFF   ← low byte at highest address
```

SP delta is **-4 on JSR**, **+4 on RTS**. The `CorruptedReturn` test
overwrites only the low byte at `A7+3` (`MOVE.B #$0E, 3(A7)`) and
verifies that `RTS` redirects accordingly — the smallest possible
silicon corruption that the tracker cannot see.

### 9.3 TRAP #n vs A-line / F-line — pushed-PC divergence

A common 68K landmine: **TRAP #n pushes the post-fetch PC** (next
instruction), but **A-line and F-line traps push PPC** (the trapping
instruction's own address). Same vector-table mechanism, opposite
intent:

```mermaid
flowchart TD
    subgraph "TRAP #n (intentional software interrupt)"
        T1["TRAP #5 at $1000"] --> T2["push SR, push PC = $1002"]
        T2 --> T3["jump to vector ((32+5)*4 = $94)"]
        T3 --> T4["handler runs"]
        T4 --> T5["RTE pops SR + PC = $1002"]
        T5 --> T6["resume at $1002 = AFTER TRAP"]
    end
    subgraph "A-line / F-line (unimplemented opcode)"
        A1["$A000 at $1000"] --> A2["push SR, push PC = $1000"]
        A2 --> A3["jump to vector 10 (A-line) or 11 (F-line)"]
        A3 --> A4["handler decodes opcode at PC, emulates, increments past it"]
        A4 --> A5["RTE pops SR + PC = $1000"]
        A5 --> A6["resume at $1000 = the opcode itself<br/>(handler must have advanced PC, or you loop)"]
    end
```

This is the Mac OS Toolbox pattern: every Toolbox call is encoded as an
A-line opcode (`$A9F4 = SysBeep`, etc.); the handler decodes the low
12 bits, dispatches, advances the stacked PC by 2, and `RTE`s. RetroCore's
`Cpu68KDapTrapEntryTests.LineA_EmulatorTrap_EntryAndRteBalance` explicitly
asserts `PC == $1000` after `RTE` from an A-line, distinct from
`Trap5_EntryAndRteBalance_TrackerBackToDepthZero` which asserts
`PC == $1002`.

### 9.4 MOVEM register save / restore

`MOVEM.L` is the workhorse of every 68K function prologue/epilogue. The
register-mask encoding is **reversed** for predecrement addressing:

| Addressing mode | Bit 0 of mask | Bit 15 of mask | Notes |
|---|---|---|---|
| `-(An)` (predecrement save) | A7 | D0 | Push order: A7..A0 then D7..D0 to high address first |
| `(An)+` / any other (postincrement restore) | D0 | A7 | Pop order: D0..D7 then A0..A7 from low address first |

`Cpu68KDapMovemTests.Movem_PushPopD0D3A0_A7BalancesAndMemoryLayoutIsBigEndianLong`
pins the final layout: for mask `$F080` (reversed → D0, D1, D2, D3, A0
predecrement) the stack from low to high reads
**D0 | D1 | D2 | D3 | A0** as big-endian longwords, and the
matching postincrement restore uses mask `$010F` (canonical) to recover
the exact same registers byte-for-byte.

### 9.5 The test fixtures

| File | Tests | Pins |
|---|---|---|
| `Cpu68KDapIntegrationTests.cs` | 3 | Basic JSR/RTS, nested 3-frame trace at innermost SUB2, BSR.W word-displacement call site |
| `Cpu68KDapStepOutTests.cs` | 1 | `tracker.GetStepOutTarget()` returns SUB1's `returnPc`; DAP installs the BP; CPU breaks there after RTS unwinds SUB2 |
| `Cpu68KDapStackMemoryTests.cs` | 1 | A7 delta -4/+4, byte-for-byte big-endian longword push verification, tracker depth matches silicon |
| `Cpu68KDapCorruptedReturnTests.cs` | 2 | Low-byte corruption at A7+3 redirects RTS; ADR 0003 tracker / silicon divergence explicit `Is.Not.EqualTo` |
| `Cpu68KDapTrapEntryTests.cs` | 3 | TRAP #5, A-line emulator trap (PPC push contract), nested trap inside JSR (depth `0→1→2→1→0`) |
| `Cpu68KDapMovemTests.cs` | 1 | Predecrement / postincrement mask encoding, BE longword stack layout, full register recovery |
| `Cpu68KDapRunLoopBreakpointTests.cs` | 4 | `machine.Run()` honors instruction BPs; no spurious stop without BP; first-of-many BP wins; clean resume after BP hit |
| `Cpu68KDapAttachDetachTests.cs` | 3 | Attach during pending TRAP picks up new frame; detach mid-frame leaves tracker + CPU intact; reattach sees existing frames |
| `Cpu68KDapMidAttachTests.cs` | 1 | ADR 0001 pure-tracker limit — mid-execution attach reports current PC only, no fake history invented |
| `Cpu68KDapRecursionTests.cs` | 1 | Duplicate-symbol frames not collapsed; depth grows linearly; full unwind drains tracker |
| `Cpu68KDapInvalidFlowTests.cs` | 1 | RTS-without-JSR — tracker drifts gracefully (no negative depth, no crash) |
| `Cpu68KDapJmpIntoMiddleTests.cs` | 1 | JMP doesn't push a tracker frame (only JSR/BSR do); DAP renders nearest-preceding `SYMBOL+offset` |
| `Cpu68KDapStackBoundaryTests.cs` | 2 | SP into code area: silent JSR overwrite + clean RTS round-trip; SP into vector table: vector silently overwritten |
| `Cpu68KDapDisassembleResponseTests.cs` | 1 | DAP `disassemble` returns one entry per instruction (not per byte) — critical for 68K's 2..10-byte variable widths |
| `Cpu68KDapScopesVariablesTests.cs` | 1 | DAP `scopes` + `variables` request returns the full 68K register layout with bit-width-aware values |
| `Cpu68KDapPartialSymbolsTests.cs` | 3 | Zero-symbol stripped binaries render as hex; partial map renders mix of names + `SYMBOL+offset`; overlapping entries — last write wins |
| `Cpu68KDapStaleBreakpointTests.cs` | 2 | stepOut BP arms at recorded returnPc + fires on hit; stale stepOut BP after corrupted-RTS remains in table (ADR 0003 documented limit) |
| `Cpu68KDapStepOutRobustnessTests.cs` | 1 | TRAP fires mid-SUB after stepOut BP armed — BP still fires correctly when SUB returns |
| `Cpu68KDapAdversarialCompositionTests.cs` | 5 | Corrupted-return during nested unwind; self-modifying return looped 4×; corrupted recursion 3-deep with outermost-frame corruption; TRAP fires DURING corrupted-return unwind; 6-deep recursion + TWO corrupted returns interleaved across the unwind (REDIRECT2 fires 4th-from-outermost, REDIRECT1 fires 2nd-from-outermost, four clean RTSes interleaved, tracker stays non-negative + drains to 0) |

The seven-phase integration plan is preserved at
[`DAP_INTEGRATION_PLAN.md`](DAP_INTEGRATION_PLAN.md); the worklog from
2026-05-23 documents every commit at
[`src/docs/worklogs/2026-05-23_MC68K_DAP_Integration.md`](src/docs/worklogs/2026-05-23_MC68K_DAP_Integration.md).

### 9.6 Manual test plan

For a human-driven walkthrough that exercises every scenario above plus
68K-only manual exercises not in the auto suite (F-line trap,
divide-by-zero, address error, supervisor/user A7 toggle, MSP on 68020+,
FPU register surface on 68040+), see
[`../../DOCS/DAP_Manual_Test_Plan_MC68K.md`](../../DOCS/DAP_Manual_Test_Plan_MC68K.md).
~80 step entries across 14 sections + 17 ready-to-load test programs.
~90 minutes for the full suite, ~10 minutes for the smoke-only path.

