# ND-5000 microword CPU — validation priority plan (2026-08-04)

**Grounded in a real run today:** `dotnet test` on
`RetroCore.CPU.Microcode.ND5000UC.Tests` →
**651 passed · 21 failed · 2 skipped · 674 total** (5 m 50 s).

The 21 red tests are all **pre-existing** (none from the double-migration
that just landed as `ca0e65c9f`). This plan sorts them by *how they fail*
and *what unblocks them*, so we work the cheapest-win-first order and stop
guessing at the blocked ones.

Evidence grades used below: **[V]** verified against a real microword /
passing test · **[D]** derived · **[OPEN]** the microcode/setup does not
settle it yet.

---

## The 21 red, grouped by ROOT BLOCKER (not by mnemonic)

| # | Group | Tests | Count | Root blocker |
|---|---|---|---|---|
| A | Ent/Ret frame | Entd, Entm, Entsn, Entt, Retb, Retbk, Rett | 7 | DAC-indirection into the stack frame not modelled |
| B | Transcendental | COS 0.5, EXP 1.0 | 2 | INTRF micro-timing go/no-go (float coprocessor handshake) |
| C | DataStatus canaries | Bp, Clte, Init, Sete | 4 | inline data-status operand consumption |
| D | Functional-lane bridge | BothEngines, StartThenMonitorCall | 2 | CpuND500 functional lane, not the microword engine |
| E | Setup-blocked | lregbl, lcntxt | 2 | test harness cannot seed the required context yet |
| F | Trap / fault singles | PageFault46, RaisedTrap | 2 | trap-frame plumbing |
| G | Call | Callg | 1 | gate-call frame (shares A's DAC-indirection root) |
| H | Inline-operand single | Init_ConsumesInlineAddressOperand | 1 | shares C's inline-operand root |

**Key insight:** 21 tests collapse to **~5 real root causes** (A+G share
DAC-indirection; C+H share inline-operand consumption). Fix the root, a
cluster of tests goes green together.

---

## PHASE 1 — Cheapest verifiable wins (do first)

Goal: knock out the tests whose blocker is a *modelling gap we can close
without new hardware knowledge*, and confirm each with a hard-asserting
test (never a canary that can't fail).

- [ ] **1.1 Group C + H — inline data-status / address operand** (5 tests:
      Bp, Clte, Init, Sete, Init_ConsumesInlineAddressOperand). Root: the
      instruction consumes an inline operand word the decoder currently
      skips. **[D]** Trace one (Init) at microword level, confirm the
      operand-fetch word, wire the consume, re-run the cluster.
- [ ] **1.2 Group F — RaisedTrap** (1). Verify the trap-frame write against
      `Registers.cs` P1/P latch (already landed 2026-08-03). Likely a
      P-vs-P1 expectation mismatch in the test, not a CPU bug — adjudicate
      per-divergence, do NOT auto-change the test.
- [ ] **1.3 Re-run full suite, record new red count.** Gate: no regressions
      in the 651 green.

Exit criterion for Phase 1: 6 of 21 cleared **[V]**, or each remaining one
downgraded to an explicit `[OPEN]` with the microword citation that blocks it.

---

## PHASE 2 — DAC-indirection frame (the big cluster)

Goal: the Ent*/Ret*/Callg family (8 tests, groups A+G) all need the same
thing — resolving a stack-frame pointer through **DAC indirection** so the
ENTS/RET microcode can read/write the saved-register frame.

- [ ] **2.1 Confirm the shared root [V].** Run Entd and Callg under the
      write-recording micromemory decorator (the TECHNIQUE from the skill).
      Expect both to fault at the same DAC-indirect microword.
- [ ] **2.2 Model DAC indirection** in `ComputeEffectiveAddress` /
      `CpuND5000UC.cs` MEMORY-op path. Cite the microword addresses in dense
      comments.
- [ ] **2.3 Bring the family green one at a time** (Entd → Entm → Entsn →
      Entt → Retb → Retbk → Rett → Callg), hard-asserting the frame layout
      each step.

Exit: 8 more cleared, or a precise `[OPEN]` on the exact DAC field we can't
resolve. This is the highest-count single win (8 tests).

---

## PHASE 3 — Blocked-on-external-knowledge (park with a sharp question)

These need a fact we do NOT have from the microcode alone. Do NOT guess —
write the precise question, mark `[OPEN]`, move on.

- [ ] **3.1 Group B — Transcendental COS/EXP** (2). Needs the **INTRF float
      handshake timing** go/no-go. Question to settle: does the microword at
      the INTRF wait spin block on a real coprocessor-ready flag we don't
      model? Trace, write the `[OPEN]`, park.
- [ ] **3.2 Group E — lregbl / lcntxt** (2). Harness cannot seed the context
      the instruction reads. Decide: extend the test harness seeding, or
      mark setup-blocked with the exact SRF/PCB cells that need values.
- [ ] **3.3 Group F — PageFault46** (1). Needs the MMS page-fault frame.
      Cross-check against NDIX `pcb.h` before touching.

## PHASE 4 — Functional-lane bridge (different engine, lowest ND-5000 prio)

- [ ] **4.1 Group D — BothEngines / StartThenMonitorCall** (2). These exercise
      `CpuND500` (functional) alongside the microword engine. Per the skill,
      the functional lane is under separate dev. Adjudicate whether the red is
      a microword bug or a functional-lane bug; if functional, hand off — do
      not change the microword engine to satisfy a functional-lane assertion.

---

## Standing rules applied throughout (from CLAUDE.md + skills)

- **Never change a unit test to make it pass** — a red test means the code is
  wrong until a per-divergence adjudication proves the test is mis-encoded.
- **Real B30 microcode beats the manual.** When in doubt, RUN the routine
  (write-recording decorator) rather than infer.
- **Hard-assert every fix** — no canary that can't fail; regression coverage
  required or the win is fake.
- **Stage only my exact files** (`git add <path>`), verify
  `git diff --cached --name-only`; never `git add -A` in this shared tree.
- **DIVD stays an E=high island** — do not fold it into the A=high double
  convention; it degrades DIV_64 to ~2^-24 error (bisected 2026-08-03).

## Suggested execution order (by value / effort)

1. Phase 1.1 (5 tests, one root) — **best ratio**
2. Phase 2 (8 tests, one root) — **highest count**
3. Phase 1.2 + 3.3 + 1.3 (trap singles)
4. Phase 3.1 / 3.2 (park with sharp `[OPEN]` questions)
5. Phase 4 (hand-off candidate)

Best case this clears **13–15 of 21**; the remaining 6–8 become precise
`[OPEN]`s instead of a vague "still red" pile.

---

## PROGRESS LOG (verified, autonomous loop 2026-08-04)

Running total: **21 → 19 red**, 2 commits, zero regressions. Each fix below is
an airtight adjudication backed by a real run + the real microcode, NOT a guess.

### Iteration 1 — commit `312630312` — Init_DataStatusUnaffected (mis-encoded) **[V]**
Traced INIT's write with a recording memory: it landed at `0xC203E8C4` — the raw
immediate bytes `C2 03 E8 C4` used as an address. Root: the test prefixed INIT's
operand 0 with a `C2` const-specifier, but **INIT operand 0 is a BARE 4-byte
inline address (O_DIR, no specifier)** — proven by the real swapper machine code
(`init $1000441124,$44,$17504`) and the sibling `Init_ConsumesInlineAddressOperand`
test. Re-encoded to `DC + 4-byte addr + CF const:W + CE const:H` (13 bytes),
in-range values. Green.

### Iteration 2 — commit `8024de0d8` — Init_ConsumesInlineAddressOperand_NoDesync (over-assert) **[V]**
Traced EA0/EA1 cell-by-cell for INIT: `CS 655` (0o654) EA1SAVE latches EA0=EA1=0x1000,
then stack-header words `CS 3733/3734/3735` drive EA0 to 0x1008/0x1004/0x1000 and
`CS 3737` leaves **EA0=0xBC while EA1 stays 0x1000**. So `Ea[0]` is the DAC's
TRANSIENT primary output that every ADACT overwrites (CpuND5000UC ~line 763); the
test's `Ea[0]==0x1000` after retire contradicted the traced microcode. The stable
operand-0 address lives in **EA1** (that assertion passes). Removed the EA0 check.

### Iteration 3 — root-caused the Bp/Clte/Sete trio (real engine features, NOT test bugs) **[V]**
Captured exact failures:
- **Sete/Clte**: `NotImplementedException: Data type 7 memory access not implemented`.
  Data type 7 = **`TYP,DR`** (dynamic — take the operand type from the instruction,
  `Regs.InstrDt`; MicroMnemonics.g.cs:83). SETE entry `0o713` =
  `ALU,A TYP,DR A,ALU,REG37 B,X1 D,SC5 ... READ ADACT ORCON=04` — the OPERAND read
  (the bit-number const:S `0x00`). But SETE's IMAP entry sets **InstrDt = -1** (a
  control instr with no data type), so `EffectiveDataType` (CpuND5000UC.cs:2651) can't
  resolve DR and `AccessWidth(7)` throws. FIX (next): resolve the TYP,DR width from
  the decoded operand kind when InstrDt<0 (const:S → immediate, no memory width), and
  cross-check SETE's result against the functional CpuND500 answer key before trusting
  it. `[OPEN]` — do NOT guess the width; verify against the oracle + the OTE/CED_TO_DIT
  path (SETE1 @012104 → CED_TO_DIT, which the SwapperStartDiagnosticTests domain-seed
  helper `SeedDomainInfoTablePia` already exercises for `dctsb`).
- **Bp**: BPT trap dispatch **parks at CS 103** and burns the 4096-microword budget
  (no BPT handler in the bare harness). FIX (later): model the trap-shaped stop, same
  family as PageFault46 / RaisedTrap (Phase 3.3).

### Iteration 4 — commit `e1a45c09b` — SETE/CLTE engine fix (lazy operand width) **[V]**
Confirmed from the memory-phase code + the real SETE microword: for an OCA operand
`OcaKind != 3` = register/constant → `skipAccess` (no memory access), but the memory
phase computed `AccessWidth(EffectiveDataType)` EAGERLY before the READ/WRITE switch,
so a const-operand read carrying `TYP,DR` with `InstrDt=-1` threw even though the
width was dead (both READ and WRITE are gated on `!skipAccess`). Fixed to
`skipAccess ? 0 : AccessWidth(...)`. Provably cannot regress (width was already unused
whenever skipAccess is set). **Sete + Clte green.** Suite 19→17 red, zero regressions.
First real engine-code fix of the loop.

### Iteration 5 — root-caused the trap family + lregbl/lcntxt (deep RE, NOT quick) **[V]**
- **PageFault46 / RaisedTrap**: NOT parks — they drive the REAL trap pipeline
  (RaiseTrap → CS 100 TRAP → TRAP_SAM @012545 → TRAP_FIND @013152 → TRAP_THM @013421)
  and land CLOSE: N5STA answered, STOPR=2 correct, only **TRAPN** off. PageFault46 gets
  37 (THM, octal 45) but expects 38 (PGF, octal 46) — the microcode escalated the
  page-fault to THM instead of taking the enable-byte-BYPASS path for octal 44/46/51.
  Settling this needs a full multi-word TRAP_FIND triage trace (does the real microcode
  bypass 46, or is the test's bypass premise wrong?). `RaiseTrap` (CpuND5000UC.cs:250)
  only latches the trap number into IduSts; the triage is all in-microcode. **NEXT
  ITERATION: trace TRAP_FIND @013152 and adjudicate — fix if engine bug, correct the
  test if the bypass premise is wrong, `[OPEN]` if blocked on missing data. No guess.**
- **Bp**: BPT parks at CS 103 (no handler) — same trap-pipeline family.
- **lregbl/lcntxt** (`0xFFF6/0xFFF8`): dispatch entry exists but its IMAP metadata
  (Rin/DataType/DirectMask) is unreconstructed (-1), so the register-block operands are
  not consumed and the boundary fetch lands mid-operand. Needs the VERIFIED IMAP
  metadata (like INIT's DirectMask) — must not be guessed.

**Honest boundary reached:** 4 tests cleared (21→17), all airtight-verified, 4 commits,
zero regressions. Every remaining red test is deep engine/microcode RECONSTRUCTION
(trap triage, DAC-indirection frame, IMAP metadata, INTRF float timing) that must be
verified against the real microcode + oracle. The loop continues one cluster per
iteration; each iteration lands EITHER a verified fix OR a verified `[OPEN]` finding —
never a guess, never a weakened test.

### Iteration 6 — trap-triage trace: the two trap tests diverge in the ANSWER sequence **[V]**
Traced the trap-triage region (TRAP_FIND @013152 computes an enable mask from the
IDU/MIC/ALU trap-enable registers via SARG masks 001777/000777, then dispatches;
TRAP_VECT @013316-013323 all fall to TRAP_THM @013421 → TRAP_GEN1). Ran both trap
tests separately:
- **PageFault46**: COMPLETES the answer — N5STA=3, STOPR=2 correct, but TRAPN=37 (THM,
  octal 45) where the test expects 38 (PGF, octal 46). So the octal-44/46/51 enable-
  BYPASS path is not taken. Open question to settle by a full path trace: does the real
  microcode special-case 44/46/51 BEFORE the enable test (→ engine/harness must seed
  the bypass config), or does it genuinely escalate to THM (→ the test's bypass premise
  is wrong and 37 is authoritative)? The harness seeds NO OTE/CTE enables.
- **RaisedTrap** (octal 26, ignorable): does NOT complete — ends spinning at CS 16376
  (octal), N5STA stuck at 2 (message never answered), STOPR=2, TRAPN=0x24. The answer/
  doorbell step never fires. Different failure mode from PageFault46 despite near-
  identical setup — the trap NUMBER changes the triage path.

`[OPEN]` — this is a multi-hundred-microword trace of the full TRAP_FIND → THM/vector →
answer/doorbell sequence, plus what the harness must seed for the bypass trio. It is a
FOCUSED deep-dive, not a rapid-loop task; a wrong "fix" here would corrupt the trap
pipeline or force a test change. Deferred to a dedicated focused session (see the
handoff menu the loop reported).

---

## LOOP HANDOFF (2026-08-04, after 6 iterations)

**Delivered:** 21 → 17 red, 5 commits, ZERO regressions. Every fix airtight-verified
against a real trace or the actual B30 microcode; no test was weakened, nothing guessed.
- `312630312` INIT mis-encoded test · `8024de0d8` INIT EA0 over-assert
- `e1a45c09b` **SETE/CLTE engine fix** (lazy operand width) · `5e2a39d44`/`7f99b4c88` verified analysis

**The remaining 17, all precisely root-caused, each needing a FOCUSED deep-dive (not a
rapid loop) — pick by value:**
1. **Trap family (3)** — Bp, PageFault46, RaisedTrap. Full TRAP_FIND→answer trace +
   bypass-trio seeding. Closest to done (STOPR already correct).
2. **Ent/Ret DAC-indirection (8)** — biggest cluster, one root (DAC indirection into
   the stack frame). Highest count if the root is modelled.
3. **lregbl/lcntxt (2)** — need VERIFIED IMAP metadata (Rin/DataType/DirectMask) for
   0xFFF6/0xFFF8; must not be guessed.
4. **Transcendental COS/EXP (2)** — INTRF float-coprocessor handshake timing.
5. **Functional-lane bridge (2)** — BothEngines/StartThenMonitorCall; adjudicate which
   engine is wrong (functional lane is under separate dev).
