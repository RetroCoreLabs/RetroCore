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
[`../../DOCS/Worklogs/2026-05-23_MC68K_DAP_Integration.md`](../../DOCS/Worklogs/2026-05-23_MC68K_DAP_Integration.md).

### 9.6 Manual test plan

For a human-driven walkthrough that exercises every scenario above plus
68K-only manual exercises not in the auto suite (F-line trap,
divide-by-zero, address error, supervisor/user A7 toggle, MSP on 68020+,
FPU register surface on 68040+), see
[`../../DOCS/DAP_Manual_Test_Plan_MC68K.md`](../../DOCS/DAP_Manual_Test_Plan_MC68K.md).
~80 step entries across 14 sections + 17 ready-to-load test programs.
~90 minutes for the full suite, ~10 minutes for the smoke-only path.
