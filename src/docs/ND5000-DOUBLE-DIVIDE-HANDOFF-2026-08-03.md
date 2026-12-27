# ND-5000 DOUBLE DIVIDE (0xE8 / DIVD) — SOLVED (2026-08-03)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\docs\ND5000-DOUBLE-DIVIDE-HANDOFF-2026-08-03.md`

**Status: SOLVED, same day.** `10.0/2.0 = 5` and `42.0/6.0 = 7` BIT-EXACT
(`0x40D0000000000000` / `0x40F0000000000000`); `FppHostMathCrossCheckTests.
DoubleDivide_ReturnsDividend_OPEN` is GREEN. Full-suite red set 35 -> **34**, and the
before/after diff is EXACTLY that one test (zero regressions; verified by a stash-baseline
run + name-by-name Compare-Object).

## RESOLUTION — what was actually wrong (four stacked engine gaps, NOT DEX64)

The handoff's §2 localization ("mantissa proven correct, DEX64 exponent path wrong") was a
MEASUREMENT ARTIFACT: SC14's `0x01900000` is the unmasked sign-XOR `SC7^SC5` whose bit 20
coincidentally equals the true fraction bit of 0.625, and the exponent overshoot was
downstream fallout of a garbage quotient. The real defects, all in the ENGINE:

1. **LCZ visibility (Conditions.cs 28/57):** DIV_64 loads LC=0o27 @024407 and its loop word
   @024411 tests the LCZ sequencer half at load+2, where the 3-word `LcLoadPipe` still
   showed the stale Lc=0 — the 24-bit mantissa loop exited after ONE pass. Fix: the
   sequencer-side LCZ test sees a load in the LAST pipe stage (end-of-F-cycle commit,
   §9.14:8555, lands before the sequencer decision two words later). Operand reads
   (B,LC / A,BMLC) keep the calibrated 3-word latency, so getbf is untouched. The LOST
   first decrement (load overwrites it) is load-bearing: it makes the loop run 25 passes,
   putting the pre-loop Q=1 "first step subtracts" seed at bit 25 and the quotient INTEGER
   bit at bit 24 = exactly what the @024443 `AND BM30,SC13` normalize test reads.
2. **64-bit chained divide step (CpuND5000UC.cs ExecuteBody):** @024411/@024441 are the HIGH
   word of a two-word step `R' = (R ± D) << 1`; their CRY,MC/CRYF,MC is the carry chain
   from the LOW word @024410/@024440, and the F-bus serial input takes the LOW word's
   pre-shift MSB (M31) into bit 0. The engine's divide override (shift-then-operate
   `(2A|M31) ± B`, calibrated for the INTEGER divide whose divide word is self-contained
   with CRY,ONE) ignored both. Discriminator = the carry select itself: only CRY,MC divide
   words take the chained path; the integer path is byte-identical to before.
3. **DIVR is the majority gate (ND-05.020.01:8379):** `DIVR = maj(¬sign(S), carry64, Q0)`,
   which emits DIRECTLY-USABLE binary quotient bits. There is NO ±1-recode pass in the
   DIV_64 epilogue; instead the restore path @024413-024417 expects an exact division to
   end with remainder −2D (`(R>>1)+D == 0` is its zero-shortcut test, @024415 re-inserting
   the sign via `A,BM37` after the logical `/2`) — which the majority scheme produces.
   Kept `!sign` for the unchained integer step (validated separately).
4. **EXCYC2 (7.3.5 rule 2) + the deferred LOW-half read:** on @024444's fall-through
   (quotient < 1, no normalize) the prefetched true path @024500 (sign XOR → SC14, EXUC)
   AND @024501 (`SC14 &= BM37`) BOTH execute as sneaks; the engine ran only one level, so
   the unmasked sign-XOR was OR'd into the result at DEX64OK (42/6 gave 116). EXCYC2 is
   implemented with a LOOP-BODY exception: it is suppressed when sneak1's predicted target
   is the breaking word itself (the loop-exit shape — the literal rule broke SHIFT_ROT /
   RESIWR / RIOM / LoopCounter counts; graded [D], see the comment at the EXCYC2 site).
   Finally, @002521 (the only OR_ENABLE-off REG37 double read) is the DEFERRED LOW-half
   twin of @002520's OR-enabled HIGH read (mirror of the @002522/@002523 store pair): it
   feeds SC10 = the dividend LOW word, which @024410 doubles as the divide's bit-streamer.
   The old "half by the word's own datatype" model fed the exponent-laden HIGH word into
   the mantissa stream (the handoff's "forced LOW, bit-identical, reverted" experiment was
   blind to it because the old loop semantics never consumed the stream).

**Files:** `src\Conditions.cs` (LCZ/AQSLZ peek), `src\CpuND5000UC.cs` (chained step + majority
DIVR + EXCYC2 + sneak C,ALU uses EvaluateAlu), `src\OperandRouter.cs` (deferred low read),
`tests\DivIntTraceDiagTests.cs` (new: W1 0x78 integer-divide trace diag; also documents that
the red `Div_W1` tests write 0xE8 = D1 / and were already red at baseline),
`tests\FppHostMathCrossCheckTests.cs` (trace columns now show SC1/SC2/SC10).

## VERIFICATION SWEEP (2026-08-03, later same day) + ONE MORE FIX + ONE OPEN

12-vector sweep via `TraceDoubleDivide_Diag` (`ND5000_DIVTRACE=1`, `_A`/`_B`):

| vector | result | status |
|---|---|---|
| 10/2, 42/6, 7/2 | 5, 7, 3.5 | BIT-EXACT |
| −10/2, 10/−2, −10/−2, −100/3, −355/113 | correct sign, same magnitude bits | ALL FOUR SIGN COMBINATIONS EXACT |
| 100/3 | 33.33333269755045 (truth 33.3333333333) | hi word EXACT, low-word tail off (~2e-8 rel) |
| 1/3 | 0.3333333233992259 | same shape |
| 355/113 | 3.1415929498925674 (truth 3.1415929203) | same shape |
| 10⁶/7 | 142857.14174 (truth 142857.14286) | same shape |

**Fix landed from the sweep (commit 6ddcf8ba3):** `Q,Q/LOG`'s word-wide Q31 takes the bit
falling out of the same word's `ALU,A,/2` (Table 33 "**" rule, ND-05.020.01:8373) — the
DIV_64 epilogue's SC13:Q / SC1:Q pair-shifts are real 64-bit right shifts. Recovers one
low-mantissa bit per epilogue shift. Regression-clean (red set 34, diff = the target test).

**OPEN — low-word last bits on NON-TERMINATING quotients (~2^-24 relative):** the loop-2
raw window is 31 bits (LC=0o36 + the break pass) but a fully exact low word needs 32, so
after the epilogue shifts the low word's tail is right-shifted garbage below the linked
bits. A full-precision model WAS reached experimentally — commit-early LCDECR (decrement
the in-flight D,LC value) + EXCYC2 "complete the in-flight iteration" (the loop-exit sneak
pair executes the loop header once more, appending the 32nd bit) — and produced
`100/3 = 0x4182AAAAAAAAAAAB`, `1/3 = 0x3FD5555555555555`, `355/113 = 0x40A487EDE0487EDE`,
`10⁶/7 = 0x4485C12492492492`: ALL 55-bit exact, correctly rounded. It was REVERTED because
the same extra append DOUBLES the integer divide's quotient (DivWord_SignMatrix: expected
6, got 13 = 2q+1; DivHalf/DivideCorpus/Sweep_NoRegressions also red): the integer loop
(@024144/45, LC=0o37) needs exactly 32 appends while DIV_64 loop 2 (@024440/41, LC=0o36)
needs 32 too — identical word shapes, different LC, no uniform local rule found. Curious
supporting scrap for the extra-pass theory: the integer epilogue @024146 HALVES the
remainder (`ALU,A,/2 SC1`), as if undoing one extra doubling. Resolution needs a third
source (real hardware measurement, a deeper pipeline doc on 7.3.5/EXCYC vs the LC counter,
or the AM2901/2903-family divide-step schematics the SAMSON ALU derives from).

**Separate issue seen while verifying (NOT divide-related):** full-suite runs of the ND5000
test project abort with "Test host process crashed: Stack overflow" at
`Getbf_AllValidFields_ValueAndFlags_MatchB30` — reproducible in full runs, NOT standalone
(3/3 standalone passes), and reproduces with the divide changes stashed (committed state),
so it is orthogonal. It appeared the same hours as the 2026-08-03 `Emulated.HW` ND-500
changes (RPHS/WPHS/MMU, commits f0cf3a436 etc.); the getbf sweep runs the functional
CpuND500 via MacroInstructionOracle.RunBoth. Needs its own investigation.

**Historical note:** the original handoff text below is kept for the record — its §2/§3
"what works / what remains" claims are superseded by the resolution above.

---

# ORIGINAL HANDOFF (superseded)

**Status:** ~90% done, PARKED by Ronny's instruction to fix higher-value items first
(REM/DIV F/D dispatch, COS/EXP) and return afterward. Everything below is COMMITTED and
REGRESSION-SAFE (full-suite red set held at 35 throughout — verified by before/after diff).

**One-line state:** `10.0 / 2.0` currently returns **40.00001** (= `5 × 2³`). The mantissa is
CORRECT; the result exponent is 3 too high. The bug is 100% localized to the DEX64
exponent-reconstruction path. The mantissa divide, operand feed, and result store are all
PROVEN correct.

---

## 1. What WORKS (committed, do not redo)

| Piece | Commit(s) | Proof |
|---|---|---|
| Route 0xE8-0xEB to the real DIVD routine (entry 1358, dt5) — was mis-routed to DIVW | dispatch switch | sweep gate green 22311/1575 |
| Operand feed: E:A double-half select on `A,ALU,REG37`, `ORA,IN/ORA,OP`, `ORB,IN` | OperandRouter case 31 + `OrOperandBank` (scoped Mpc 1358..1376) | SC5=divisor, SC7=dividend load correctly |
| Mantissa 64-bit divide (DIV_64 loop) | (pre-existing loop, now fed real data) | quotient mantissa = 0.625 CORRECT |
| Result store to D1's E:A pair (OR,N pair-write: @002522 own OrEnable→E high, @002523 OR,N-deferred→A low) | `ConvertAwareDestBank` `deferredDoubleLow` (scoped 1358..1376) | E1=SC5, A1=SC6 land correctly |

**Diagnostic tool (committed):** `tests\FppHostMathCrossCheckTests.cs :: TraceDoubleDivide_Diag`
(env `ND5000_DIVTRACE=1`, opt `ND5000_DIVTRACE_A/_B`; default 10/2). Tick-by-tick trace of
the DIVD prologue (@002516..002540), DIV_64 core (@024400..024540), a raw sequencer-field
decode of the DEX64 branch words, and the E:A store. This is the tool to resume with.

**Validation is HOST-MATH ONLY.** The functional `CpuND500` double-divide answer key is
itself BROKEN (10/2 → `0x0000000080000000`), so the differential oracle is useless here.
The RED test to turn green is
`FppHostMathCrossCheckTests.DoubleDivide_ReturnsDividend_OPEN` (microword decoded to a host
double vs real a/b). The guard `MacroOracleDoubleDivideCorpusTests.
DoubleDivide_RoutedToDivd_StillDivergesPendingDiv64Bringup` just pins "not done yet".

---

## 2. The REMAINING bug (100% localized)

The DIVD floating divide computes the mantissa quotient (DIV_64 loop) and the result
exponent (EXPRUT/DEX64) SEPARATELY. The mantissa is right; the exponent is wrong.

**Exponent path, traced word-by-word for 10/2 (all values verified from the trace):**
- `EXPRUT_0` @024513: `SC4 = SRF4 & SC5` = divisor exp field `0x40800000`.
- @024514: `SC3 = SRF4 & SC7` = dividend exp field `0x41000000`.
- `DEX64_1` @024530: `SC4 = SC3 - SC4` (ALU,A-B CRY,ONE) = `0x00800000` → exp **diff = 2**
  (bias cancelled). CORRECT so far.
- `DEX64TS` @024455: `SC4 = BM36 ^ SC4`, BM36 = `0x40000000` → `SC4 = 0x40800000` → exp
  field **258 = exp 2**. **This is where it's wrong: the answer needs exp 3.** The
  normalize `+1` (for a quotient in [1,2), i.e. 1.25→0.625) is NOT applied here.
- `DEX64OK` @024473: `SC4 = SC14 | SC4`. **SC14 = `0x01900000`** — it holds the mantissa
  fraction `0x100000` in the low bits BUT ALSO stray high bits `0x01800000` in the
  exponent-field region (bits 24,23). OR-ing that into SC4 pushes exp field 258 → **262 =
  exp 6** = the ×8 error.
- `DNZRO64` @024476: `SC5 = SC4 | SC13` → result hi `0x41900001`.

**Root shape:** the quotient 1.25 is in [1,2) and needs one post-divide normalize
(mantissa ≫1, exp +1). That normalize is either missing or misapplied. Both symptoms — the
exponent short by 1 AND SC14's leading bit stuck at bit 24 — are that one missing normalize.

---

## 3. Hypotheses DISPROVEN (do NOT re-try these — rigorous negatives)

1. **"@024444 wrongly skips the SHDQ64 branch that masks SC14."** DISPROVEN by decoding the
   raw sequencer fields: @024444 `CondSeq=1 InvSeq=1 TrueType=JMP→SHDQ64 FalseType=NEXT
   TestObj=9(COND,MZRO)`. Its condition reads @024443 = `AND BM30, SC13`, where **`BM30` is
   octal 30 = `1<<24` = `0x01000000`** and **`Dest=24` is a scratch latch, NOT SC13** (SC13
   stays `0x03`). So `0x01000000 & 0x03 = 0` → MZRO=1 → `takeTrue = 1^1 = 0` → NEXT. The
   engine skips SHDQ64 **correctly** (it only fires when SC13 has bit 24). SHDQ64 is not the
   missing normalize.

2. **"SC10 carries the dividend's exponent into the 64-bit high remainder and pollutes the
   divide."** DISPROVEN empirically: forced @002521 (the only `OrEnable=0` REG37 double read
   → SC10) to deliver the LOW word (0) instead of the exp-laden high word → result
   **bit-identical** (`0x419000017FEFF7FC`). So the loop's high-remainder does NOT affect the
   output; the exponent error is on the EXPRUT/DEX64 side, not the mantissa loop. Reverted.

**Net:** the mantissa loop, operand feed, and store are ruled out. The bug is in the DEX64
exponent-reconstruct + SC14-mantissa-combine, which is `C,ALU`(condition-selected ALU op) /
`ALUF`(false-path ALU) / `EXUC`(sneak) dual-ALU territory (@024444/024447/024450/024451/
024454/024461/024464/024477).

---

## 4. RESUME PLAN (when you come back)

1. Re-run `TraceDoubleDivide_Diag` (ND5000_DIVTRACE=1) to reload the picture.
2. **Audit the engine's EXUC + `C,ALU`/`ALUF` dual-ALU handling** in `CpuND5000UC.cs` against
   what the DEX64 words expect: which ALU result goes to the D dest vs the sneak, how
   `CRYF,MC`/`CRY,MC` chain, and — critically — **where the [1,2) normalize (mantissa ≫1,
   exp +1) is supposed to happen** and why it isn't. Compare a KNOWN-GOOD `C,ALU/ALUF` user
   that already passes (the `DIV64L1/L2` loop words @024410/024411, or sqrt `SQRTF_11`
   @020414) against the DEX64 path to spot the divergence.
3. Find where SC14 gets its stray high bits `0x01800000` (it appears during the @024444 tick
   — likely its EXUC sneak) and where it should be masked to the mantissa field.
4. Fix, then confirm `DoubleDivide_ReturnsDividend_OPEN` goes green AND the full-suite red set
   stays ≤ 35 (before/after diff — the discipline that caught a bad blanket fix earlier).

**Key addresses:** DIVD prologue @002516-002540 (dec 1358-1376); DIV_64 core @024400
(dec 10496); loop DIV64L1 @024410 / DIV64L2 @024440; EXPRUT_0 @024513; DEX64TS @024455;
DEX64OK @024473; DNZRO64 @024476; normalize candidates BDIV64 @024445 / SHDQ64 @024500 /
FLOAT_RUND @024533.

**Masks (octal BMnn = `1<<nn`):** BM26 = `1<<22` = `0x400000` (mantissa implicit bit); the
mantissa-fraction mask SC3 = BM26-1 = `0x003FFFFF`; BM30 (oct) = `1<<24` = `0x01000000`;
BM36 = `0x40000000` (exp bias bit); BM37 = the SC14 mantissa mask used by SHDQ64.

**Register roles (10/2):** SC5=divisor word, SC6=divisor low, SC7=dividend word, SC1=dividend
mantissa (0.625→`0x00500000`), SC2=divisor mantissa (0.5→`0x00400000`), SC4=result exp field,
SC14=result mantissa (+stray bits, the bug), SC13=low result bit, Q=raw quotient accumulator.

---

## 5. Related
- Memory: `project_nd5000_coverage_audit` (full running log + this handoff pointer).
- Skill: `nd5000-microcode`.
- Sibling FP win to mirror the method: the FLOAT divide fix (DIVTAB reciprocal seed) in the
  same coverage-audit memory — cracked by reverse-engineering the algorithm, not blind
  pipeline models.
