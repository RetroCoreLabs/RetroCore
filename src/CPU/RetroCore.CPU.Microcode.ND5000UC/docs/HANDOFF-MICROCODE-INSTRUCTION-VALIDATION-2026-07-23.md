# HANDOFF — ND-5000 microcode instruction/opcode validation vs the macro CPU oracle

**Date:** 2026-07-23
**From:** octobus/context lane session (now focusing on CPU/ACCP/octobus)
**To:** the LLM taking over microword instruction/opcode bring-up
**Repo/branch:** `E:\Dev\Repos\Ronny\RetroCore`, branch `ethernet-ii-controller-fixes`
**Lane boundary:** this handoff is the **macro-instruction axis** (Axis B). It does NOT include the
mailbox/MICFU axis (Axis A) or the octobus/ACCP transport — those stay with other sessions.

---

## Your mission

Make the **microword** ND-5000 CPU (`CpuND5000UC`, runs the real MICRO-5800-B30 microcode one 128-bit
word per tick) execute the full ND-500/5000 macro-instruction set **correctly**, validated against
the **functional** `CpuND500` interpreter (and the ND-500 Reference Manual) as the oracle. Two kinds
of work:

1. **Coverage** — teach the microword dispatch/engine the opcodes it currently can't run (biggest:
   2-byte opcodes).
2. **Correctness** — fix the systematic divergences where it runs but gets a wrong result/flag.

You drive this with an existing zero-cost differential harness — you do NOT hand-write expected
values; the functional CPU is the answer key.

---

## The tools that already exist (use these, don't rebuild)

### A. Mass differential sweep — your primary dashboard
`src/CPU/RetroCore.CPU.Microcode.ND5000UC/tests/JsonVectorSweepTests.cs`
- Replays **~24,000 functional golden vectors** (`Emulated.Tests.ND500/TestData/JsonTests/
  Comprehensive/*.json`, 188 files; each vector has bytes + initial + final + status) through the
  **microword** engine only, and diffs X/A/E regs + Z(bit5)/C(6)/S(7)/O(9) flags + touched RAM
  against `final`. Buckets: **MATCH / DIVERGE / UNSUPPORTED(threw)**.
- Two tests: `Sweep_AllGoldenVectors_Report` (prints the landscape) and
  `Sweep_NoRegressionsAgainstBaseline` (a gate that SCREAMS on regression).
- Run: `dotnet test --filter Sweep`.
- **BASELINE (2026-07-21): match=2503, diverge=1538, unsupported=19687, ZERO crashes.** Update the
  gate thresholds up as you improve; never let them regress.
- Harness recipe (if you need to replicate): new `CpuND5000UC`, `Cs.LoadImage(cachedBytes)`,
  `ArrayMicroMemory` 256KB, `State.Mpc=130`, seed `Wrf[i]/[4+i]/[12+i]` from i/a/e + flags from
  initial st + P=pc,B,R,L; write code at PC **+ 8×0x03 NOOP terminators** (else the retire-step
  prefetch throws on 0x00); `StepOneMacroInstruction` prime + maxInstructions.

### B. Per-instruction oracle (both engines, byte-exact) — your adjudication tool
- `MacroInstructionOracle.RunBoth(code, seed)` (+ memory-aware overload
  `RunBoth(code,seed,bReg,memSeed,memCheck)`): runs the SAME bytes+seed one instruction through
  BOTH engines and diffs `MacroOracleState` (P,L, X1-4=Wrf[0..3], A1-4=Wrf[4..7], E1-4=Wrf[12..15],
  flags Z/C/S/O). Use `DiffSemantic` (excludes P) — the microword P runs exactly ONE fetch AHEAD at
  the `StepOneMacroInstruction` boundary (prefetch convention, NOT a divergence).
- Bridge `MacroOracleNd500Bridge` maps CpuND500 ↔ canonical state (X1-4 = ND-500 "I1-I4"). Flag
  parity is PINNED both sides: Z=bit5,C=bit6,S=bit7,O=bit9 (CpuND500 Ref Manual 6.5.1 Table 7 ==
  microword layout).
- Corpus test pattern: `tests/MacroOracle*CorpusTests.cs` (Float, DoubleAdd, DoubleSubMul,
  FloatDivide, IntArith, ...). Add one per family you bring up.

### C. The dispatch map (the weak layer — where most bugs live)
- `docs/dispatch-map-b30.json` (source of truth you edit) → generator `tools/ND5000FieldGen` →
  `src/Generated/DispatchMapB30.g.cs` (GENERATED — never hand-edit). Rows carry optional
  `dataType`/`rin`/`directMask`/`directSizes` overrides.
- **This map is a [D]-grade reconstruction — the IMAP PROM was never dumped.** Opcode→microentry
  assignment is the least-trustworthy layer. Verify every change against the real microcode listing
  and the manual (see Method below).

---

## The landscape (what to attack, in priority order)

From the 2026-07-21 sweep baseline:

1. **2-byte opcodes = 17,574 of 19,687 unsupported (74%).** The microword `FetchAndDispatch` decodes
   the single-byte prefixes `0xFC/FD/FE/FF` but the *dispatch* for the extended opcodes behind them
   is largely absent. **This one feature unlocks the most coverage — do it first.** (BY/H arithmetic,
   many system ops, CLRK etc. live here.)
2. **Systematic divergences (1538), NOT scattered bugs:**
   - SUBTRACT diverges are ONLY the C flag (borrow-vs-carry convention) — register results correct.
   - COMPARE all-diverge — carry convention + the double-compare-low-word issue (see below).
   - DIVIDE — the DIVF/DIVD reciprocal-normalize fast-path +1 gap (see "known hard" below).
   - FLOAT transcendentals (sin/cos/exp/log/atan) partial.
   - SYSTEM (lind), STRING (scpuno), NEG of ±0.0 float (-0.0 vs +0.0).
3. **Unmodeled microcode features** surfaced by throws: `ST,ACCA`, `A,ALU,REG37`, data-type-7 mem,
   `A,SPEC,LA`, `A,PXBM`, `COND,IRALT`, ~108 IndexOutOfRange. Fix opportunistically as families need
   them.

---

## Method (MANDATORY — this is where past months were lost)

1. **The microword engine is NOT automatically authoritative, and neither is the functional CPU.**
   The ND-500 Reference Manual (ND-05.009.4) covers BOTH CPUs — the functional CpuND500 follows it
   correctly. Historically, most divergences turned out to be **microword dispatch/decode bugs**, a
   few were functional-side, and the "microword is the anomaly / functional is wrong" framing was a
   costly wrong assumption. **Per-divergence adjudication:** surface both states + a manual/microcode
   citation; escalate the genuinely ambiguous ones to Ronny. Don't auto-trust either engine.
2. **Verify every opcode/dispatch change against ground truth BEFORE landing it:**
   - the real microcode listing `microcode/MICRO-5800-B30.md` and labels
     `docs/MC/MICRO-5800-B30.LABE` (in the ND5000UC repo: `E:\Dev\Ronny\ND5000UC\`), AND
   - the functional decoder's own opcode math (`CpuND500.Fetch.DetermineDataType`: datatype =
     opcode `variantNumber` indexed into `[BY,H,W,F,D]`), AND
   - the ND-500 manual.
   Example win: the whole ADD/SUB/MUL/DIV block was systematically mislabeled in the dispatch JSON
   (had BY where W belonged, etc.); it was fixed only by cross-checking the decoder variant math —
   BY/H adds are the 2-byte `0xFC34/0xFC38` forms, word add is `0x54` not `0x5C` (which is DOUBLE).
3. **⚠️ KNOWN LISTING BUG — do not trust printed ORCON/MARG in `MICRO-5800-B30.md`.** The generator
   mis-splits the overlapping 8-bit MARG immediate into `ORCON=`/`IX*2`/`SCAL` tokens. For any
   ORCON/MARG/scaling value decode the RAW control-store word: `new Microword(cs.Hi[a], cs.Lo[a])`.
   (A top-of-file warning + inline notes were just added to that .md; see also
   `MicrowordDecodeTests` for the raw-decode pattern.) All OTHER decoded fields are reliable.
4. **NEVER hack a C# special-case to force a match** — it destroys the whole point (fidelity to real
   microcode). If the microcode-as-decoded genuinely yields the "wrong" value, the gap is a
   mis-decoded field or a missing hardware behaviour — pin it, or flag it for a real hardware trace;
   don't paper over it.
5. **Double-register half-order is E=HIGH, A=LOW** (functional `ReadDoubleRegister = (E<<32)|A`).
   Seed doubles E←high32, A←low32. (An earlier "A=high" note was poisoned — corrected.)

---

## Known-hard / deferred (don't grind these blind)

- **DIVF/DIVD fast-path +1:** float divide is bit-exact except when the divisor mantissa is exactly
  0.5 (÷4, ÷8, ...), which takes a fast path (024177-024211) that omits a +1 exponent normalize. All
  intermediates were dynamic-traced and the model faithfully executes the decoded ops → genuinely
  produces exp 258 where 259 is needed. The +1 is NOT in the traced ALU ops → needs a **known-good
  hardware microword trace** or a mis-decoded field; NOT crackable by static analysis; NOT to be
  C#-hacked. `MacroOracleFloatDivideCorpusTests` guards it (ExpectMatch=false on those cases).
- **Double COMPARE (COMPD):** entry 161 COMP @000241 is a single microword that structurally compares
  only the HIGH 32 bits — correct for same-sign different-value doubles, wrong for equal-high/
  differing-low and some opposite-sign cases. OPEN: is high-half-only legit ND-5000 behaviour, or
  should D1 COMP dispatch to a different multi-word entry? Needs the double-compare entry identity.
- **Double DIVIDE (0x80):** throws `QVACC not implemented (CS 4406)` — blocked at microcode level.
- **Two manual-review questions for Ronny** (functional-axis, documented in
  `docs/ORACLE-CORPUS-FINDINGS-2026-07-21.md` with ⚠️ MANUAL REVIEW callouts): (Q1) logical-op
  short-constant sign-extension, (Q2) one-operand accumulator write-back. These are the functional
  CPU's axis — surface, don't silently "fix".

---

## Where things stand (already landed, don't redo)

Float ADD/SUB/MUL, double ADD/SUB/MUL, float COMPARE, float DIVIDE (except the 0.5-mantissa fast
path) all bit-match the functional oracle. Integer reg-reg arith validated. The AAP FP coprocessor
(`src/Aap.cs`) is built and has DoubleAdd/SubBA/Mul ready. See memory `nd5000-instruction-oracle`
and the findings docs for the blow-by-blow.

## Key files
- Plan: `docs/ORACLE-VALIDATION-PLAN-2026-07-21.md`
- Findings: `docs/ORACLE-CORPUS-FINDINGS-2026-07-21.md`, `docs/dispatch-map-b30.json`
- Sweep: `tests/JsonVectorSweepTests.cs`; Oracle: `tests/MacroInstructionOracle*.cs`,
  `tests/MacroOracle*CorpusTests.cs`; raw decode: `tests/MicrowordDecodeTests.cs`
- Microcode ground truth (ND5000UC repo): `E:\Dev\Ronny\ND5000UC\microcode\MICRO-5800-B30.md`,
  `docs/MC/MICRO-5800-B30.LABE`

## Coordination
- Commit hygiene: shared working tree — commit ONLY your delta (per-file `git add`), never sweep
  other sessions' WIP. Don't mention tooling authors in commit messages.
- Suite must stay green after every change; the Sweep gate must never regress.
- The DIT/PIA/swapper-boot work and octobus/ACCP transport are a DIFFERENT session's lane — leave
  `SwapperStartDiagnosticTests`, the octobus/mailbox files, and the DIT model to them.
