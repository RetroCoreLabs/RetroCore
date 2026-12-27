# ND-5000 macro-instruction oracle — coverage summary (2026-07-21)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\ORACLE-COVERAGE-SUMMARY-2026-07-21.md`

One-page status of the axis-B macro-instruction oracle: cross-check the microword `CpuND5000UC`
(real `MICRO-5800-B30` control store, ground truth) against the functional `CpuND500` interpreter,
one macro instruction at a time, at register + flag (+ memory) level.

## What was built (all on branch `ethernet-ii-controller-fixes`)

| Piece | File | Role |
|---|---|---|
| Canonical state | `tests/MacroOracleState.cs` | P/L, X/A/E, Z/S/C/O; `FromMicro`/`ToMicro`, `Diff`/`DiffSemantic` (P excluded) |
| Functional bridge | `tests/MacroOracleNd500Bridge.cs` | `FromNd500`/`ToNd500` via `IND500Cpu`; flags at ST1 bits Z=5/C=6/S=7/O=9 |
| Driver | `tests/MacroInstructionOracle.cs` | `RunBoth(code, seed[, B, memSeed, memCheck])` - runs one instruction on both, diffs regs/flags/memory |
| Corpora | `tests/MacroOracleCorpusTests.cs`, `MacroOracleMemCorpusTests.cs`, `MacroOracleBranchTests.cs` | register/const/two-operand/memory/compare/branch families |
| Root-cause diags | `tests/FunctionalDecodeDiagTests.cs`, `CompFlagDiagTests.cs` | decode check + COMP overflow-flag convention lock |
| Findings | `docs/ORACLE-CORPUS-FINDINGS-2026-07-21.md` | ⚠️ MANUAL REVIEW (Q1/Q2/Q3) + full evidence |

Full suite: **171 tests green.** The microword P sits one instruction-fetch ahead of the functional
PC at the step boundary (documented prefetch); `DiffSemantic` excludes P, branch tests normalise it.

## Validated: 30+ instruction cases byte-exact on BOTH engines

- **Unary reg:** NEG (incl. 0, INT_MIN, 0x7FFFFFFF), INV (incl. ->0), CLR.
- **Logic:** AND (const<0x20 + register), XOR (register, incl. ->0 and sign), OR (**register** form).
- **Two-operand arith:** SUB2 (incl. =0, borrow, INT_MIN overflow), DECR (incl. ->0, ->-1, overflow).
- **Compare:** COMP const + register (less/equal/greater); TEST (zero/nonzero operand).
- **Memory:** STZ, INCR (read-modify-write), reverse-store W1=:, MOVE - result MEMORY compared too.
- **Branch:** IF = (taken + fall-through), IF < / IF > (agreement across seeded flags), BY GO, H GO.

## Open: 9 divergences, 3 mechanisms - ALL functional-CpuND500 (microword correct throughout)

See `ORACLE-CORPUS-FINDINGS-2026-07-21.md` for the evidence and the manual-review questions.

1. **OR-constant sign-extension (Q1).** Functional over-sign-extends the 6-bit short constant for
   logical ops (`OR 0x33` -> uses 0xFFFFFFF3). ISOLATED: `OR W1 R2` with the same values agrees ->
   the OR operation is fine, only the constant path. Spec `nd500-dis.c`: short const = unsigned 0-63.
2. **One-operand accumulator write-back (Q2).** `+ - * /` with a single constant operand leave the
   destination unchanged; the microword computes `X1 := X1 op k`. ISOLATED: COMP (subtract-for-flags,
   no write-back) and the two-operand/register forms agree -> defect is the implicit-accumulator
   write-back on the one-operand forms.
3. **COMP overflow flags (Q3).** On signed overflow, microword = RAW (S=raw sign, O=1); functional
   COMP = corrected (S = rawSign XOR overflow, O=0). Fully locked in `CompFlagDiagTests` (7 cases).
   Fix: functional COMP should emit raw flags like SUB2.

## What's next (needs external input - the autonomous frontier is reached)

- **Ronny:** adjudicate Q1/Q2/Q3 (all functional ND-500 fixes; the microword is authoritative here).
  Each is locked as a trip-wire test, so applying a fix flips the case and re-validates automatically.
- **More coverage** needs verified opcodes not in the current corpus (H/BY/D data widths, shifts,
  two-byte opcodes, float A/E ops). These were NOT guessed - supply the encodings and they slot in.
- **Phase C (the swap):** once the functional divergences are resolved, invert the oracle so the
  microword CPU validates the functional CPU / real traces.
