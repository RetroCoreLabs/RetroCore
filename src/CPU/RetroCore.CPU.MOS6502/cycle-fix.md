# MOS6502 — Cycle / Bus-Trace Accuracy: Status & Fix Plan

**Scope:** `RetroCore.CPU.MOS6502` (NMOS 6502 + WDC 65C02).
**Last surveyed:** 2026-06-15, against the Tom Harte *SingleStepTests/65x02 v1* corpus.
**Decision in force:** *Option A* — measure and document; do **not** pursue full
cycle-exactness yet (no in-tree machine needs sub-instruction bus timing). This
document is the map for picking the work up later.

---

## 1. TL;DR — where we are

| Dimension | Result |
|---|---|
| **Final state** (registers + RAM) | **256 / 256 opcodes pass** — ~2.56M cases (10 000 × 256) |
| **Per-cycle bus trace** | **96 / 256 opcodes fully accurate**; 160 diverge |
| State correctness of the 160 "cycle-diverging" opcodes | still **100% correct** — they end in the right state, they just don't reproduce every internal bus cycle |

The 160 divergences are **not logic bugs**. They are *missing (or, in a few cases,
spurious) internal bus cycles* — the 6502 accesses the bus on **every** clock
cycle, including "dummy" reads/writes that our **logical** execution model does not
emit. Almost every divergence is "expected *N* cycles, got *N−1*".

### Two real fixes already landed (context)

While building the harness, two genuine accuracy bugs were found and fixed (both
verified against the MAME `m6502` microcode and the 6502 spec):

1. **Indexed-read phantom soft-switch read** — `LDA $C08C,X` etc. did an
   *unconditional* dummy read at the **base** address. Real silicon reads the
   un-fixed-up address (`(base&$FF00)|((base+X)&$FF)`) and **only on a page
   cross**. The phantom base read toggled the Apple II Language Card and broke the
   Disk II / DOS 3.3 boot. Now page-cross-guarded for reads, **unconditional for
   RMW** (matches `lda_abx` vs `asl_abx` in MAME).
2. **Page-cross `+1` cycle applied to stores/RMW** — the penalty is read-only;
   stores and RMW are fixed-length. Suppressed via
   `MOS6502Instruction.WritesMemoryOperand`.

See `mos6502_indexed_read_phantom_softswitch` in the agent memory for the full
story. These are *already merged* and are independent of the open work below.

---

## 2. How the harness validates the bus

The Tom Harte JSON gives, per case: `initial`, `final` (regs + sparse RAM), and
`cycles` — an ordered list of `[address, value, "read"|"write"]`, **one entry per
clock cycle**. We now validate all three:

- **`TestBus6502`** (`tests/Cpu6502TestFixture.cs`) records every byte-level bus
  access into `Trace` when `Recording` is set. `ReadMemory16`/`WriteMemory16` log
  **two** entries (the 6502 touches the bus one byte per cycle).
- **`SingleStepTestRunner.RunSingleTest(test, validateCycles, out cycleErr)`**
  (`tests/SingleStep/SingleStepTestRunner.cs`) compares the recorded trace to the
  `cycles` array element-by-element (count, then address/value/direction).
- **`SingleStepTests.Survey_CycleAccuracy`** (`[Explicit]`,
  `tests/SingleStep/SingleStepTests.cs`) runs a sample per opcode and prints the
  per-opcode accuracy map.

Run it:

```
dotnet test RetroCore.CPU.MOS6502/tests/RetroCore.CPU.MOS6502.Tests.csproj `
  --filter "FullyQualifiedName~Survey_CycleAccuracy"
```

> The corpus (~1.1 GB across 256 files) is **not committed** — it is fetched on
> demand by `TestDataDownloader` and cached locally. State validation
> (`TomHarte_Opcode`) is the committed gate; cycle validation is informational.

---

## 3. What is **not** aligned (root-cause map)

All 160 diverging opcodes, grouped by the **single bus behavior** that has to be
modeled to fix them. Counts are exact and sum to 160.

| # | Group | Count | Root cause (what the real chip does, we don't) | Example |
|---|---|---|---|---|
| 1 | **Implied / accumulator** (2-cycle) | 28 | A dummy **read of PC+1** on cycle 2 (operand byte that's discarded) | `$18` CLC, `$0A` ASL A, `$E8` INX (exp 2, got 1) |
| 2 | **Stack push/pull** | 4 | Dummy read of PC+1; pulls also pre-read the stack | `$48` PHA (3→2), `$28` PLP (4→2) |
| 3 | **Branches** (taken / page-cross only) | 8 | Taken branch: dummy read of the *old* PC high; page cross: a second fixup read | `$D0` BNE, `$F0` BEQ (3→2 when taken) |
| 4 | **JAM / KIL** | 12 | The chip hangs, driving the bus ~11 cycles; we stop after the opcode fetch | `$02`,`$12`,`$22`,…,`$F2` (11→1) |
| 5 | **Control flow** JSR/RTS/RTI/BRK/JMP | 6 | Bespoke internal cycles (stack scratch reads); `JMP`/`JMP ()`/`JSR` also do a **spurious** operand read via `fetch()` | `$60` RTS (6→3), `$4C` JMP (3→**4**), `$20` JSR (6→**7**) |
| 6 | **Stores** (zp/abs/indexed/indirect) | 22 | `fetch()` runs for stores too → a **spurious read of the store target**; indexed/indirect stores also miss their index dummy read | `$85` STA zp (3→**4**), `$9D` STA abs,X (5→**6**), `$81` STA (zp,X) wrong cycle 2 |
| 7 | **zp,X / zp,Y reads** | 16 | Dummy read of the **un-indexed** zp address before the indexed read | `$B5` LDA zp,X, `$B6` LDX zp,Y (exp 4, got 3) |
| 8 | **(zp,X) / (zp),Y reads** | 16 | A dummy read during pointer formation ((zp,X)) / page-cross read ((zp),Y) | `$A1` LDA (zp,X), `$B1` LDA (zp),Y (exp 6, got 5) |
| 9 | **RMW** — illegal family + legal `zp,X` | 48 | Missing the index dummy read and/or the **dummy write-back** of the un-modified byte | `$16` ASL zp,X (6→5), `$1F` SLO abs,X (7→6), `$03` SLO (zp,X) (8→6) |

> **Already cycle-perfect (in the passing 96):** immediate, zero-page reads,
> absolute reads, the **legal** RMW `zp` / `abs` / `abs,X` forms (`$06`,`$0E`,`$1E`
> ASL …) — the recent fixes made legal indexed RMW exact — and most plain
> stores' data paths. The 96 are the "clean" modes with no internal dummy cycle.

### Two distinct failure shapes

- **Missing cycle** (groups 1–4, 7–9, most of 6): we emit *fewer* accesses than the
  chip. Fix = *insert* the dummy access at the right point.
- **Spurious cycle** (group 5 `JMP`/`JSR`, group 6 stores): we emit an *extra*
  access — `fetch()` is called unconditionally in `ExecuteOne`, so even
  non-reading opcodes (stores, `JMP`) read their "operand". Fix = *don't* fetch for
  write-only / no-operand opcodes.

---

## 4. Approaches to fix (with value & risk)

### Approach A — Do nothing (current decision)
- **What:** keep the logical model; harness + survey stay as the accuracy map.
- **Value:** zero risk; state is 100% correct; 96/256 already cycle-exact; nothing
  in-tree (Apple I/II, C64 boot, …) needs sub-instruction bus timing.
- **Risk:** none. **Cost of deferral:** cannot do cycle-exact effects (C64 raster
  demos, VIC-II badlines, precise CIA/raster IRQ timing, bus-timed copy protection)
  until one of the approaches below is taken.

### Approach B — Targeted dummy-cycle insertion (incremental, in the current pipeline)
- **What:** add the missing bus accesses (and remove the spurious ones) per group
  in §3. Highest-leverage, lowest-risk first:
  1. **Implied/acc PC+1 dummy read** (group 1) — one change, ~28 opcodes.
  2. **Stop fetching for stores / JMP** (groups 5–6 "spurious") — removes extra
     reads, ~16 opcodes; also the most "wrong" behavior (a real extra bus access).
  3. **zp,X / zp,Y and (zp,X)/(zp),Y dummy reads** (groups 7–8) — ~32 opcodes.
  4. **RMW write-back / index dummy** for the illegal family (group 9).
  5. **Stack, branches, control flow, JAM** (groups 2–5) — most bespoke.
- **Value:** can reach ~100% incrementally; each step is independently shippable and
  measurable against `Survey_CycleAccuracy`. Keeps the fast logical execution.
- **Risk:** **medium**. `fetch()` is called unconditionally in `ExecuteOne`, so
  making it conditional/per-mode touches the hot path shared by **every** 6502
  machine. Each inserted access is a *real* extra bus cycle — harmless on RAM/ROM
  but observable on I/O (which is exactly why it matters, and why it must be exact).
  **Every step must re-run the 256/256 state gate** to prove no logic regressed.

### Approach C — Cycle-stepped (micro-op) core rewrite
- **What:** rewrite execution as a true per-cycle state machine — one bus access per
  `Tick()`, like MAME's `om6502.lst` microcode or VICE. Cycle/bus accuracy is then
  correct **by construction**.
- **Value:** 100% cycle + bus exact for free thereafter; the right foundation for
  cycle-exact machines and for sub-instruction interrupt/DMA (`RDY`/badline) timing.
- **Risk:** **very high**. Full rewrite of the hot path; per-cycle dispatch has a
  performance cost; enormous regression surface; every machine must be re-validated.
  This is a project, not a patch.

### Approach D — Declarative per-opcode "bus-cycle script" (hybrid)
- **What:** keep logical execution; attach to each opcode a data-driven list of the
  bus cycles it performs, replayed to produce the trace / drive timing.
- **Value:** cycle-accurate trace without rewriting execution logic.
- **Risk:** **medium**. Two sources of truth (logic vs. script) that can drift;
  data-dependent cycles (page cross, branch taken, RMW) make the script non-trivial;
  arguably more total complexity than Approach B for the same result.

---

## 5. Recommendation

1. **Stay on Approach A** until a concrete machine needs cycle-exact timing
   (first candidate: a cycle-exact C64 with VIC-II raster / badline effects).
2. **When needed, take Approach B incrementally**, in the order listed, using
   `Survey_CycleAccuracy` as the scoreboard and the 256/256 `TomHarte_Opcode` state
   suite as the regression gate after every step.
3. **Reserve Approach C** for the point where true sub-instruction timing
   (mid-instruction IRQ/DMA, `RDY` mid-cycle) is required — Approach B cannot fully
   model *when within an instruction* the bus is touched relative to a halt.
4. **Do not adopt Approach D** unless Approach B proves to fight the architecture.

## 6. To turn cycle validation into a hard gate (future)

Once a group from §3 is fully fixed, gate it: have `TomHarte_Opcode` call
`RunTestFile(path, validateCycles: true)` for that opcode's hex and assert
`CycleFailedTests == 0`. Until then `Survey_CycleAccuracy` stays `[Explicit]` and
informational so the suite reflects *state* correctness (the contract we actually
hold today).
