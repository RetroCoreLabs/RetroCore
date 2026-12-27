# ND-5000 Coverage — Plan to 100% Green (2026-07-30)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\COVERAGE-GREEN-PLAN-2026-07-30.md`

Goal: every `tests\*ManualCoverageTests.cs` case GREEN, the `Sweep_NoRegressionsAgainstBaseline`
gate GREEN, and `scripts\validate-coverage-matrix.ps1` GREEN — with NO skips (a red only ever
means "real defect not yet fixed", never "un-runnable"). Baseline this plan starts from:
**151 pass / 77 fail / 0 skip** across the 13 classes.

Rule for every task: fix the WRONG core (adjudicate vs B30 microcode / manual / nd500x), align all
three cores (functional CpuND500 + nd500x + microword CpuND5000UC), regenerate the JSON corpus for
the touched family, re-run the sweep + the manual test, and flip the matrix row to VERIFIED. Never
weaken or skip a test to go green.

---

## Phase A — Test-layer truthing  (IN PROGRESS, agent a5992b801a9a4130c)
Make every red mean a real defect, not a test/harness artifact.
- **A1** Fix `BranchManualCoverageTests` — the ~22 branch reds are the uncompiled P-skew-delta /
  flag-seeding assumptions. Verify actual oracle P + flag behaviour, correct the tests; any residual
  divergence stays red as a real finding.
- **A2** Fix `ShiftManualCoverageTests` — `ShaByteHalf_SignFill`, `ShrByteHalf_RotateWrap`: confirm
  SHR rotate direction + SHA sign-fill against the microword; correct test or flag real divergence.
- **A3** Extend the oracle (`MacroInstructionOracle` / `MacroOracleState` / bridge): seed PIA via the
  DIT/PCB (`pcb_pia`@0xC8, PcbBase = SRF17*256+0x800; precedent `SeedDomainInfoTablePia`); add the
  **K flag** (ST1 bit8); add a CALL→ENTx two-instruction / pending-call + frame (B/PREVB/RETA/L)
  seed. Then update the SYSTEM/CALL/CONTROL/IO tests to use it.
- **Exit:** the 38 privileged/frame/trap reds become real pass/fail; the ~24 BRANCH/SHIFT reds are
  either green or reclassified as genuine defects. Recount.

## Phase B — Decode/dispatch fixes  (microword-only, mechanical)
Undecoded opcodes throwing in `DispatchMapB30`. Each: add the map entry (edit
`docs\dispatch-map-b30.json` + hand-insert into `src\Generated\DispatchMapB30.g.cs` preserving
comments), align, regen corpus, test green.
- **B1** Byte MUL `0xFC44` + byte DIV `0xFC4C` memory-form (share-entry pattern like SUB/ADD).
- **B2** AND-BI `0xFDCC` (AND_BI @003250) + XOR-BI `0xFDFC` (XOR_BI @003255).
- **B3** SET1 BY `0xFC87` / H `0xFC88`.
- **Tests turned green:** `MulByte_OverflowKeepsCarryClear`, `DivByte_DivideByZero_And_IntMin`,
  `AndBit_ManualFlags_CoverageGap`, `XorBit_ManualFlags_CoverageGap`, `Set1Byte/Half_*`.

## Phase C — Functional-core / microword corrections  (align 3 cores + regen)
- **C1 CIND** — functional `Cind` never computes `In = In*(upper-lower+1)+index` nor sets Z/S/O
  (only maintains K/IX). Implement per microcode, align nd500x, regen `SYSTEM_cind`. → `Cind_*`.
- **C2 WDUS** — functional `Wdus` stores memory but runs no ST,SAVA. Add Z (+S) per microcode
  RDUS/WDUS family, align, regen. → `Wdus_*`.
- **C3 COMPARE byte/half width-mask** — microword subtracts full 32-bit instead of masking to
  datatype width (known-open, CpuND5000UC.cs ~1719). Mask both ALU inputs for BY/H compare. →
  `WidthMasking_*` (4 tests).
- **C4 Unsigned-branch carry inversion** — suspected functional `CpuND500` inverted carry test on
  `0xD4/D6/D8/DA` (IF<< / IF>> family). Adjudicate vs microcode, fix the wrong core, regen. →
  `IfUnsigned*Go_*`.
- **C5 smovn D-type** — 160 real diverges: microword D-element (8-byte) destination addressing
  differs from functional. Adjudicate + fix, regen `STRING_smovn`.
- **C6 Bmove / Sloca / Phyladr** — investigate each (`BmoveByte_*`, `Sloca_FindsElement_SetsZ`,
  `Phyladr_ResolvesPhysicalAddressIntoI1`); fix the wrong core, regen.

## Phase D — Adjudications (need Ronny's call)
Microword-vs-manual/functional divergences where authority is genuinely unsettled. Each: surface
both states + the microcode/manual citation, Ronny decides, then align + set the test's expected.
- **D1** ABS(INT_MIN) S-flag: microword S=1 (result bit31) vs manual §10.15 / functional S=0. →
  `AbsWord_ManualFlags`.
- **D2** LADDR/RLADDR/BLADDR S-flag: microcode ST,SAVA S=addr bit31 vs functional hard-coded
  S=false. → `Laddr_HighAddress_SetsSignPerMicrocodeStSava`.
- **D3** Any BRANCH/SHIFT residual from Phase A that turns out microword-vs-manual (SHR rotate
  direction, IF-ST bit).

## Phase E — Corpus widening  (generator + regen; closes the enumeration gaps)
The sweep is thin where the generator is thin. Widen, regen, then the sweep itself guards these.
- **E1 SHIFT** — only count `$1` today (972 cases). Add 0, +count→S, +count→Z, width−1, negative
  counts (right/rotate/sign-fill), abs(count)≥width IOV; all-ones / INT_MIN operands.
- **E2 BRANCH** — never seeds flags (1416 single-polarity). Emit taken AND not-taken per condition;
  replace the 780 identical LOOP vectors with step>0 / step<0 / loop-back / fall-through / step==0
  IOV register-index vectors; Z=1 & S=1 modified-index LOOPI/LOOPD.
- **E3 COMPARE** — add dirty-high-bit byte/half operands so the sweep catches C3; half TEST + BI
  comp/test.
- **E4 SYSTEM** — rdus/wdus BY/H/W forms (corpus is BI-only); zero-address + high-address (bit31)
  laddr/rdus for Z/S polarity.
- **E5 CONTROL/CALL** — regen degenerate `CONTROL_init` (real 3-word-operand + stack header) and the
  degenerate CALL frame vectors (real B/PREVB/RETA) once Phase A harness lands.

## Phase F — PSUM implementation
- **F1** Implement microword operand route `A,ALU,REG37` (`OperandRouter.ReadA`) so PSUM (`0xFD00`
  family) executes; align, regen `ARITHMETIC_psum`. → `PsumWord_ManualFlags`. (Currently ALL psum
  goldens are un-exercised — the sweep counts them unsupported.)

## Phase G — Native-float arithmetic codec  (HARD / possibly blocked)
- **G1** Root-caused to `CpuND5000UC` CS `0o20400` (case-12 `A+B F/2` shifting carryOut into bit31) +
  EXUC `0o20401`. sqrt + all transcendentals return wrong values. Blocked on the ND-5000 HW figures
  (Fig 48/49, the F/2 shift-in) which are NOT in the text-only manual.
- **G2** Unblock path (pick one): (a) obtain the figures/scanned HW description; (b) reverse-engineer
  the shift-in from nd500x's float implementation + a full B30 microtrace of a known sqrt; (c)
  differential-fit against the functional codec on a swept float corpus. Until then these 4 tests
  (`SqrtF1_*`, `Transcendental_Value_Manual_OPEN` ×3) stay RED as the honest signal.

## Phase H — Green gate + close-out
- **H1** All 13 classes green (or only Phase-G codec red if still blocked — call it out explicitly).
- **H2** `Sweep_NoRegressionsAgainstBaseline` green; raise the match floor / lower the diverge
  ceiling to lock every gain (per the baseline-log discipline).
- **H3** Re-run `scripts\build-coverage-matrix.ps1` + `merge-coverage-patches.ps1`; flip fixed rows
  to VERIFIED; `scripts\validate-coverage-matrix.ps1` green.
- **H4** Commit the test layer + each fix (align nd500x in its own repo). Update
  [[project_nd5000_coverage_audit]].

---

### Dependency order
A → (B, C, F run parallel) → D (needs Ronny) → E (needs A harness for CALL/CONTROL) → G (independent,
long pole) → H. B is fastest ROI (pure decode). G is the long pole and may remain the only red.
