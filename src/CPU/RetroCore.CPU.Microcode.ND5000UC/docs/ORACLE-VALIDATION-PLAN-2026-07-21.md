# ND-5000 microcode CPU — instruction validation by oracle (plan, 2026-07-21)

Goal (Ronny, 2026-07-21): use the **functional ND-500/5000 macrocode CPU** (`CpuND500`, believed
solid) as an **oracle** to validate the **microword CPU** (`CpuND5000UC`, running the real B30
microcode) as we add HW components / parsing — instruction by instruction, at **register and flag
level**. Then **invert**: once the microword CPU is trusted, run IT as the authority to validate the
functional interpreter (and later real ND-5000 traces / the external API oracle).

Evidence grades: **[V]** verified in code this session, **[D]** derived, **[A]** assumption (marked),
**[OPEN]** unknown.

---

## Three oracle axes — keep them distinct (do not conflate)

| Axis | Reference (authority) | Under test | Layer | Status |
|---|---|---|---|---|
| **A — mailbox** | microword `CpuND5000UC` | hand-written `Nd500MicrocodeServicer` | MICFU / mailbox | IN PROGRESS (other session, `MailboxOracleRunner.cs`, from `CARVER-REQUEST-...-ORACLE-INTEGRATION`) |
| **B — macro instructions** ← THIS PLAN | functional `CpuND500` | microword `CpuND5000UC` | one macro instruction, register+flag+memory | NEW |
| **C — the swap** | microword `CpuND5000UC` | `CpuND500` / real HW traces / external API (LR-5) | same | LATER (this plan's O6) |

Axis B validates the microword CPU we are *building*; Axis C is the payoff once B is broadly green.

---

## What already exists to REUSE (verified this session — do NOT rebuild)

- **`CpuND500` single-step + register surface** [V]: `ExecuteOneClockCycleImpl` (via
  `CpuBase.ExecuteOneClockCycle(IsStepping)`), `RunUntilStop(maxSteps)`, and the typed accessors
  `IND500Cpu.ReadRegister(ND500Register)` / `WriteRegister(...)` (`CpuND500.cs:71,124`). So the
  oracle can seed arch state, step ONE instruction, and read back registers with no new plumbing.
- **A comprehensive scenario generator** [V]: `Emulated.Tests.ND500/Validation/` —
  `ComprehensiveTestOrchestrator` + `ComprehensiveArithmeticGenerator` / `...Logical` / `...Shift` /
  `...Compare`, the `ComprehensiveTestScenario` model, and JSON export in the `ND500Test` format
  (`ComprehensiveTestExporter`). Plus `TestND500_StatusBits.cs`, `TestND500_RegisterChanges.cs`,
  `ND500OpcodeTester`, `ND500TestGenerator`, and `TestND500_CompareWithNd500as.cs` (already
  cross-checks the functional CPU against the `nd500as` assembler). **This IS the test corpus** — a
  scenario already carries {initial arch state, instruction bytes, expected post-state} computed by
  the ND-500 side.
- **The microword CPU's macro machinery** [V]: `FetchAndDispatch` (opcode → `DispatchMapB30` → IMAP
  entry), the WRF/SRF register files, status flags, and `Tick()`. Guard tests
  (`InstructionFamilyTests`, `MacroOperandTests`, `AdactMemoryTests`) already run real macro ops.
- **The cross-assembly test wiring** [V]: `Emulated.Tests.ND100` now ProjectReferences BOTH
  `Emulated.HW` (has `CpuND500`) and the Nuget `CPU.Microcode.ND5000UC` (has `CpuND5000UC`) — the exact bridge Axis
  B needs already exists (added by the Axis-A session). A new `Emulated.Tests.Oracle` project (or a
  folder in an existing dual-referencing project) can see both CPUs.

**Consequence:** Axis B is mostly *adaptation*, not new machinery. The three genuinely-new pieces are
the **state map**, the **microword single-instruction stepper**, and the **replay+diff driver**.

---

## The comparison model (per macro instruction)

For each scenario `(initialState, instructionBytes, dataType, operands)`:
1. **Seed** identical architectural state into BOTH CPUs (registers, flags, and a memory window).
2. **Step exactly one macro instruction** on each.
3. **Diff** the post-state: register file + status flags + touched memory + final P.
4. **Classify** any divergence (below) and record instruction+operands+both states.

"One macro instruction" on the microword side = tick microwords until the next **instruction-boundary
fetch** (`G,OOPS`/`G,TOOPS`/`G,COOPS`, i.e. `word.Get ∈ {4,7,14}`) retires the current op and P
points at the next opcode. `CpuND500` already retires one instruction per `ExecuteOneClockCycle`.

Divergence classes:
- **UNIMPLEMENTED** — microword CPU throws (a decoded-but-unbuilt field/op). Expected while building;
  becomes the work queue.
- **MISMATCH** — both complete, states differ. A real bug — but see the tie-breaker: it may be the
  *oracle* that is wrong.
- **AGREE** — locks in as a regression test.

---

## The crux: the state map (ND-500 arch ↔ microword Wrf/Srf/status)

`CpuND500` exposes ND-500 *architectural* registers (`ND500Register`: P, the X/A/… banks, status).
`CpuND5000UC` holds them in its microarchitectural files. The mapping pinned this session [V]:
`Wrf[0..3]=X1..X4`, `Wrf[4..7]=A1..A4`, `Wrf[8..11]=SC1..SC4`, `Wrf[12..15]=E1..E4`, … ; process
context (P/L/PS/DOM) as used by CNTXTLOAD. Deliverable O1 = a bidirectional
`Nd5000ArchState { P,L, X[4], A[4], E[4], status flags, memWindow }` with adapters:
- `FromNd500(CpuND500)` / `ToNd500(CpuND500)` — via the typed `ND500Register` surface.
- `FromMicro(CpuND5000UC)` / `ToMicro(CpuND5000UC)` — via `Regs.Wrf/Srf/P/L/status`.

**[OPEN] flag semantics parity:** the two must agree on status-bit meaning (Z/C/O/sign and the ND-500
PS bits). Pin this FIRST against `TestND500_StatusBits.cs` + the microword `Conditions`/status ops;
do not assume a 1:1 bit map. This is the single highest-risk item — a wrong flag map turns every
compare into noise.

---

## Phases

### O1 — State map + flag-parity pin  [MICROWORD HALF DONE; CpuND500 half BLOCKED on Axis-A]
`MacroOracleState` + microword `FromMicro`/`ToMicro`/`Diff` DONE + round-trip validated (commit
41394fe16). Canonical macro state = P,L, X1-4=Wrf[0..3], A1-4=Wrf[4..7], E1-4=Wrf[12..15], main-status
Zro/Sgn/Cry/Ovfl (0/1). **BLOCKED:** the `FromNd500`/`ToNd500` adapters + the flag-parity pin against
`TestND500_StatusBits` need a project referencing `Emulated.HW` (CpuND500); that reference is Axis-A's
uncommitted WIP, so it waits until Axis-A lands (Ronny's call, 2026-07-21). **Gate: flag map [V].**

### O2 — Single-instruction steppers  [DONE for the microword side]
`CpuND500`: already `ExecuteOneClockCycle`. `CpuND5000UC`: `StepOneMacroInstruction()` ticks to the next
instruction-boundary fetch (GoopsFlag), with a runaway-budget guard. Validated: retires exactly one
instruction (instr 1 effect, instr 2 untouched) + guard throws on a starved DIV. Commit 0f904b971.

### O3 — Replay+diff driver  [M]
`OracleCompare(scenario)`: seed both (O1), step both (O2), diff register+flag+memory+P, return a
typed result {AGREE | UNIMPLEMENTED(field) | MISMATCH(diffs)}. Feed it ONE hand-written ADD first,
end to end.

### O4 — Corpus replay over implemented families  [M]
Drive the existing `Comprehensive*Generator` scenarios (arithmetic, logical, shift, compare) through
`OracleCompare`, restricted to the families already built in the microword CPU (loads/stores, MOVE,
ADD/SUB, MUL, integer DIV, AND/OR/XOR, NEG/INV/CLR, INCR/DECR/STZ, TEST/COMP, IF-branches, GO). Emit
a coverage+divergence report. **This is the first real yield.**

### O5 — Triage + fix loop  [ongoing]
For each divergence: classify, root-cause against the B30 microcode, fix the microword CPU (or, if the
oracle is wrong, the functional CPU — see tie-breaker), lock a regression test. Same empirical loop
that landed the copy engine and LADDR. Grow the corpus as families/fields come online (PXBM, OPSTRD,
two-byte pages, AAP/FP once it lands).

### O6 — The swap (authority inversion)  [L, later]
Once the microword CPU passes a broad corpus, invert Axis B → Axis C: the microword `CpuND5000UC`
becomes the reference. Uses: (a) regression-guard the functional `CpuND500`; (b) validate against real
ND-5000 execution traces at register+flag level (needs a trace source — [OPEN]); (c) back the
external instruction-oracle API (LR-5) so callers validate their own ND-5000 instruction
implementations against ground-truth microcode — the ND-100↔ND-110-microcode setup, reborn.

---

## Open decisions (surface before O4)

1. **Tie-breaker authority when B disagrees.** The functional `CpuND500` is *also* under development,
   so a MISMATCH does not automatically indict the microword CPU. Proposed precedence:
   microcode-manual [V] > `nd500as`/`nd500x` C emulator (the existing `CompareWithNd500as` precedent)
   > whichever of the two CPUs has a cited source. **Recommend:** treat the microword CPU as
   *suspect-by-default* only for fields it has just implemented; treat the functional CPU as suspect
   for anything it hasn't cross-checked against `nd500as`. Decision needed from Ronny.
2. **Corpus source of truth:** generate expected post-state from `CpuND500` live, or from the frozen
   `ND500Test` JSON (which may already be `nd500as`-validated)? Frozen JSON is more trustworthy but
   narrower. Recommend: JSON where it exists, live `CpuND500` to broaden.
3. **Where the harness lives:** new `Emulated.Tests.Oracle` project, or a folder in the existing
   dual-referencing `Emulated.Tests.ND100`. Recommend a dedicated project to keep the two engines'
   references explicit.

## Risks
- **[OPEN] flag-map parity** (O1) — highest risk; pin before anything else.
- **[A] instruction isolation** — assumes non-trapping arithmetic/logic/move/branch can be stepped in
  isolation with no context/MMS. True for the initial families; FP/AAP, MMS-addressed, and
  trap-raising instructions are OUT of initial scope (gated on those components).
- **[OPEN] which CPU is right** — decision 1; without a tie-breaker the loop can "fix" the microword
  CPU toward an oracle bug.
- **Shared-tree hygiene** — Axis A is active in the same tree; commit only Axis-B files, never sweep
  `Nd500MicrocodeServicer.cs`/`MailboxOracleRunner.cs`/other-session WIP.

## Method
Same empirical loop used throughout: drive a real scenario, diff, root-cause each divergence against
the microcode/manual, fix, lock a regression test. Never guess a flag or field — mark `[OPEN]` and pin
by trace/manual. Ronny's rules apply: no LINQ, no `foreach` hot paths, dense comments, unit tests only
(no standalone programs), `dotnet format`, no assistant mention in commits, no process kills.
