# Macro-instruction oracle — first corpus findings (2026-07-21)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\ORACLE-CORPUS-FINDINGS-2026-07-21.md`

> ## 🟢 FLOAT ARITHMETIC LANDED (2026-07-21) — AAP coprocessor + dispatch fix, oracle-validated
> The float (single-precision) ADD/SUB/MUL family now runs on the microword CpuND5000UC and
> **bit-matches the functional CpuND500** in the oracle (11/11 register-register cases agree;
> full suite 173/173 green, the prior 171 untouched). What was built:
> - **`src\Aap.cs`** — the AAP ("Additional Arithmetic Processor") FP engine: a self-contained
>   ND-500 native-float codec (mirrors `Emulated.HW…ND500Float`/`ND500Double` byte-for-byte, since
>   this NuGet CPU can't reference Emulated.HW) plus the primitives `SingleAdd`/`SingleSubBA`(B−A)/
>   `SingleMul` (and Double* + Div* for later). The single-precision path uses the SAME IEEE-single
>   intermediate as the functional Add.cs, so results are identical, not approximate.
> - **`CpuND5000UC.ExecuteBody`** — an `AAP2,<fp-op>` word (type 2, ops ADD=8/SUBBA=16/MUL=2) with
>   `TYP,F` now computes the FP result into a latch (`Regs.AapResult` + Z/S/O); a later `AAPSYNC`
>   word delivers it onto the F-bus so the destination write + `ST,SAVF` use it instead of the
>   `ALU,FZRO` placeholder. Implemented status `ST,SAVF` (case 6): Z=result==0, S=MSB, C=0,
>   O=float-overflow — the exact functional convention.
> - **Dispatch fix (verified, not assumed)** — the functional `DetermineDataType` decodes variant 3
>   of the add/sub/mul families to `DataType.F`: `Fn+ = 0x58-5B`, `Fn- = 0x64-67`, `Fn* = 0x70-73`.
>   Corrected those 12 rows in `docs\dispatch-map-b30.json` (were mislabeled H/BY) to point at the
>   real microcode entries **ADDF 002167 / SUBF 002230 / MULF 002355** with datatype F, and
>   regenerated `DispatchMapB30.g.cs`. Only those 12 lines changed.
> - **Tests:** `tests\MacroOracleFloatCorpusTests.cs` (`FloatCorpus_AllAgree`).
>
> **Still pending (staged next):** DOUBLE add/sub/mul (needs the 64-bit AAP operand-half plumbing
> + A/E-register readout + `AccessWidth(TYP,DF)`; mapping `0x5C/0x68/0x74` → the D-entries is
> DEFERRED until then because an 8-byte operand read currently throws). Float/double DIVIDE
> (reciprocal DIVF / `Q*DIV` loop DIVD). COMPF/COMPD (status folded from AAP, different mechanism).
> These remain the known Q2 open divergences below (word tests still use the double bytes).

> ## ‼️ CORRECTION (2026-07-21, after checking the ND-500/ND-5000 manual) — READ FIRST
> An earlier version of this doc concluded "the microword is authoritative and the functional
> CpuND500 is the anomaly; fix the functional CPU." **That conclusion was WRONG - it was an
> unchecked assumption.** The ND-500 Reference Manual **ND-05.009.4** explicitly covers BOTH CPUs:
> *"The ND-5000 uses the same instructions as the ND-500"* (p.58); *"valid for both... the name
> ND-5000 is also valid for the ND-500 and vice versa"* (p.95). The manual documents COMP as a
> *"true comparison"* with `S = signbit XOR overflow`, O cleared (Ch 10.9 / COMPARE.md), and lists
> `0x5C` etc. as the DOUBLE-precision accumulator forms. **The functional ND-500 (both the C
> `nd500x` and the C# `CpuND500`) implement the manual correctly.** Therefore the divergences below
> are most likely **bugs in the microword `CpuND5000UC` opcode→microcode-entry DISPATCH** - the
> `[D]`-grade / derived mapping that is the known "gap" (InstructionFamilyTests: "a wrong [D]
> assignment surfaces here as a wrong result"). The fix target is the MICROWORD dispatch table, NOT
> the functional CPU. Nothing in the functional C/C# was changed. The Q1/Q2/Q3 text below is kept
> for history but its "fix functional" direction is SUPERSEDED by this correction.
>
> ## ✅ STATUS (2026-07-21, after verification)
> - **Q3 (COMP flags) — FIXED in the microword.** Verified the real COMP microcode @000241
>   (`ST,SAVC` + `COND,MSEXO`) produces the corrected sign `S = signbit XOR overflow`, O cleared -
>   matching the ND-500 manual (Ch 10.9) and the functional CpuND500. The bug was the microword
>   emulator's `ST,SAVC` (CpuND5000UC case 5) copying raw flags like SAVA. Fixed; both engines agree.
>   The functional C/C# were correct and untouched.
> - **Q2 (0x5C/0x68 integer-vs-double) — root cause VERIFIED, fix PENDING (larger/riskier).** The
>   emulator's `DispatchMapB30` datatype column is shifted for the arith blocks. Correct values from
>   the ND-500 manual (nd500x `nd500_instructions.c` + `ARITHMETIC.md` octal):
>     `Wn+ = 124B (0x54)`, `Fn+ = 130B (0x58)`, `Dn+ = 134B (0x5C)`  [byte/half adds are 2-byte 176064B/176070B]
>     `Wn- = 140B (0x60)`, `Fn- = 144B (0x64)`, `Dn- = 150B (0x68)`
>   The map currently has 0x54→BY, 0x58→HW, 0x5C→W (and the same shift on the `-` block). The ADD
>   entry (000267=183) is correct; only the per-opcode DATATYPE is wrong. **Before changing the map**
>   two things must be checked: (1) the microword's DOUBLE-precision add path actually works (else
>   0x5C→DF throws), and (2) the InstructionFamilyTests that use 0x5C as a "word add" must be
>   retargeted to 0x54 (the real word-add). **MUL/DIV UNRESOLVED:** the manual octal says
>   `Dn* = 350B = 0xE8`... RESOLVED (2026-07-21): read the manual MULTIPLY/DIVIDE sections. The
>   WHOLE arithmetic family is systematically misassigned in the emulator. Correct table (ND-500
>   manual ARITHMETIC.md, octal→hex):
>
>   |     | Word | Float | Double |
>   |-----|------|-------|--------|
>   | ADD | 124B/0x54 | 130B/0x58 | 134B/0x5C |
>   | SUB | 140B/0x60 | 144B/0x64 | 150B/0x68 |
>   | MUL | 154B/0x6C | 160B/0x70 | 164B/0x74 |
>   | DIV | 170B/0x78 | 174B/0x7C | 350B/0xE8 |
>
>   So `0x74 = Dn*` (double MUL, not word) and `0xE8 = Dn/` (double DIV, not word); the real WORD
>   mul/div are `0x6C`/`0x78`. The emulator's InstructionFamilyTests use 0x5C/0x68/0x74/0xE8 as
>   "word" ops - those are the DOUBLE opcode bytes. Root cause: the reconstruction wrongly included
>   BY/HW in the single-byte block (BY/HW adds are two-byte 0xFC34/0xFC38), shifting the datatype
>   lanes. FIX SCOPE (large, coordinated - not a one-line edit): (1) correct DispatchMapB30 for the
>   whole ADD/SUB/MUL/DIV family (datatypes + word entries at 0x6C/0x78); (2) the microword must
>   have working FLOAT/DOUBLE add/sub/mul/div paths (integer word paths at 0x54/0x60/0x6C/0x78 are
>   the ones the current tests actually exercise); (3) retarget every InstructionFamilyTests /
>   oracle case that uses 0x5C/0x68/0x74/0xE8-as-word to the real word bytes 0x54/0x60/0x6C/0x78.
>   Given the microword is 171-green today, this is a staged refactor to do deliberately, not a
>   blind sweep.
>
> ## ⚠️ (SUPERSEDED) earlier manual-review questions
> The oracle found 8 divergences. I re-read the CPU spec (per your instruction). The spec
> RESOLVED the direction in the microword's favour in every case, but two need your final call
> because they touch a documented manual convention. **Decisions needed:**
> 1. **Short constant sign-extension for LOGICAL ops (OR/AND/XOR).** Spec `nd500-dis.c` treats
>    the short constant `0x00-0x3F` as **unsigned 0-63** (`addr_code & 0x3F`), matching the
>    microword (OR `0x0C|0x33=0x3F`). The functional CpuND500 sign-extends it (Manual "Table 13")
>    → `0xFFFFFFF3` → `0xFFFFFFFF`. **Q: should logical-op short constants be sign-extended?**
>    Evidence says NO (disassembler + real microcode agree). If you concur, this is a
>    functional-CpuND500 fix (don't sign-extend the constant for logical ops).
> 2. **One-operand accumulator write-back for +/-/*//.** The microword computes `X1 := X1 op k`;
>    the functional side leaves X1 unchanged. **Q: confirm the one-operand accumulator form writes
>    back to the implicit register** (I believe yes; needs a functional-side fix). See root-cause
>    section for the exact mechanism. **Corroborating datum (2026-07-21):** `COMP W1 k` (0x34 =
>    subtract-for-flags, NO write-back) AGREES on both engines across less-than/equal/greater flag
>    edges - so the functional subtract+flag path itself is correct; the defect is specifically the
>    one-operand form's use of the implicit accumulator (it neither reads nor writes I1 the way the
>    microword does). This narrows the fix to the +/-/*// one-operand handlers.
> 3. **COMP sign/overflow at the INT_MIN boundary (found 2026-07-21 by the overflow-edge pass).**
>    `COMP W1 1` with X1 = 0x80000000 (INT_MIN): the compare's subtract `0x80000000 - 1` overflows.
>    - microword B30: **S=0, O=1** (raw result 0x7FFFFFFF has sign bit clear; overflow flagged).
>    - functional CpuND500: **S=1, O=0** (sign as if the signed comparison is negative; no overflow).
>    Crucially **SUB2 of the identical subtraction AGREES** (both S=0, O=1), so the functional COMP
>    computes its S/O by a DIFFERENT rule than the functional SUB2, while the microword is
>    self-consistent. The carry-flag spec (`spec/ND500_CARRY_FLAG_CONVENTION.md`) covers C (both
>    engines agree there) but is SILENT on the COMP S/O overflow convention. **Q: at the overflow
>    boundary, should COMP set RAW flags (S=sign of raw result, O=overflow) like SUB2 - which is
>    what the real microcode does - or a comparison-corrected S with O suppressed?** Evidence
>    (microcode + SUB2 self-consistency) points to RAW; if you concur this is a functional COMP fix.
>    **FULLY CHARACTERISED (CompFlagDiagTests, 7 cases locked):** the two engines follow a
>    deterministic rule and diverge iff the subtract overflows —
>    - microword B30 (RAW): `S = sign bit of raw (X1-X2)`, `O = signed overflow`;
>    - functional COMP (corrected): `S = rawSign XOR overflow` (true signed ordering), `O = 0` always.
>    Z and C agree throughout. When no overflow the rules coincide (agree); on overflow they differ
>    exactly as above. So the fix is: functional COMP should emit RAW flags (like SUB2), matching the
>    real microcode.
>
> Both/all fixes live in the functional ND-500 CPU (the other axis) — I have NOT touched that code.

## What ran

The cross-engine macro-instruction oracle (axis B) now runs a corpus of register/constant
ALU instructions through **both** engines from an identical seed, one instruction each, and
compares every architectural register + Z/C/S/O flag:

- **Under test:** microword `CpuND5000UC` ticking the real `MICRO-5800-B30` control store
  (`StepOneMacroInstruction`).
- **Answer key:** functional `CpuND500` interpreter (`ExecuteOneClockCycle` until the
  instruction retires).

Driver: `MacroInstructionOracle.RunBoth(code, seed)`. Corpus + trip-wire test:
`tests/MacroOracleCorpusTests.cs`. Every opcode/operand form in the corpus is one the existing
`InstructionFamilyTests` already proved decodes correctly on the **microword** side, so a
divergence is a genuine microword-vs-functional finding, not a bad test vector.

The diff format is **`name=functional!=micro`** (answer-key value first, under-test second).
P is excluded from the semantic compare (documented `StepOneMacroInstruction` prefetch: the
microword P sits exactly one next-instruction-fetch ahead of the functional PC).

## Result: 10 agree, 8 diverge (18 total)

### Agree — byte-exact on every register AND flag [V]
`NEG W1` (incl. 0 and INT_MIN), `INV W2`, `CLR W1`, `XOR W1 R2`, `AND W1 0x0F`,
`ADD W1 +0`*, `SUB2 R1 -7`, `DECR R1`.

*`ADD W1 +0` agrees only because the correct result equals the seed (X1 stays 0); it is **not**
evidence the functional side executed the add — see below.

### Diverge — OPEN, pending per-divergence adjudication
| Instruction (bytes) | seed | functional (answer key) | micro B30 (under test) | micro correct? |
|---|---|---|---|---|
| `OR W1 0x33` (A0 33) | X1=0x0C | X1=**0xFFFFFFFF**, S=1 | X1=0x3F | yes (0x0C\|0x33=0x3F) |
| `ADD W1 +2` (5C 02) | X1=1 | X1=**1** (unchanged), Z=1 | X1=3 | yes (1+2=3) |
| `SUB W1 -3` (68 03) | X1=10 | X1=**10** (unchanged), Z=1 | X1=7, C=1 | yes (10-3=7) |
| `SUB W1 -10` (68 0A) | X1=10 | X1=**10** (unchanged) | X1=0, C=1 | yes (10-10=0) |
| `SUB W1 -5` (68 05) | X1=2 | X1=**2** (unchanged), Z=1 | X1=0xFFFFFFFD, S=1 | yes (2-5=-3) |
| `MUL W1 *6` (74 06) | X1=7 | X1=**7** (unchanged), Z=1 | X1=0x2A | yes (7·6=42) |
| `DIV W1 /5` (E8 05) | X1=42 | X1=**42** (unchanged), E1=0x80000000, S=1 | X1=8 | yes (42/5=8) |
| `DIV W1 /7` (E8 07) | X1=1000 | X1=**1000** (unchanged), E1=0x80000000, S=1 | X1=142 | yes (1000/7=142) |

## Reading of the evidence (NOT yet adjudicated by Ronny)

- In **every** diverged case the **microword B30 result is the correct arithmetic** with clean
  flags.
- The **functional CpuND500** leaves the destination register at its **seed** for
  ADD/SUB/MUL/DIV (constant form), and writes **all-ones** for OR. That is the signature of an
  instruction that was **not executed / mis-decoded**, not one that computed a wrong value.
- The split is by ENCODING, not by operation: the **constant-operand** single-accumulator forms
  `OR 0xA0, ADD 0x5C, SUB 0x68, MUL 0x74, DIV 0xE8` diverge, while `AND 0xE4` (also constant)
  and every **register-operand** form (`XOR R2`, `SUB2 R1`, `DECR R1`) agree.
- The functional decoder is table/spec-driven (no `case 0x68` switch), so the likely locus is
  the functional CPU's **opcode/operand-mode decode** of these specific single-byte accumulator
  opcodes with a short-constant operand.

**Verified (traced/measured):** the numbers above, and that the microword result is arithmetically
correct in all 8. **NOT verified (do not state as fact):** that the functional CPU is the wrong
one, or the exact root cause in its decoder. Per the oracle plan the tie-break is per-divergence
adjudication — Ronny calls it. This doc is the evidence packet for that call.

## Root-cause dive (read-only, 2026-07-21) — reframes the finding

`FunctionalDecodeDiagTests` asks the functional ND-500 decoder what it makes of each opcode
(decode only, no execution). Result: **the functional decoder decodes all of them CORRECTLY** -
`OR`→'or', `ADD`→'+', `SUB`→'-', `MUL`→'*', `DIV`→'/', `AND`→'and', all as len=2 with ONE
`CONSTANT_SHORT` operand (XOR as REGISTER). So this is **NOT** a decode/opcode-table gap. The
divergence is in **execution / operand semantics**. Two distinct mechanisms:

1. **OR — short-constant SIGN-EXTENSION [V, arithmetic-confirmed].** The functional side
   sign-extends the 6-bit short constant `0x33` (bit 5 set → negative → `0xFFFFFFF3`), giving
   `0x0C | 0xFFFFFFF3 = 0xFFFFFFFF`, S=1. The microword treats the operand as `0x33` →
   `0x0C | 0x33 = 0x3F`. `AND W1 0x0F` only AGREED because `0x0F < 0x20` (bit 5 clear), so no
   sign-extension fires - it is not evidence the two engines share the logical-op constant
   convention. **Open adjudication:** does the ND-5000 sign-extend the short constant for
   logical ops? The functional side follows "Ref Manual Table 13: constants sign-extended"
   (SignExtendConstant); the microword B30 (real microcode, ground truth) does NOT for OR.
2. **ADD/SUB/MUL/DIV — one-operand accumulator write-back missing [OBSERVED].** The functional
   destination stays at its seed (X1 unchanged) while the microword writes the correct result.
   The instruction decodes as a single CONSTANT_SHORT operand with no explicit destination; the
   microword uses the implicit accumulator (W1=X1) as source AND destination. The functional
   one-operand '+'/'-'/'*'/'/' handlers appear not to apply that implicit-accumulator write-back
   (needs a functional-side execution trace to name the exact line - not done here to avoid
   touching the other axis' code).

### Spec re-read (2026-07-21) — resolves direction, both toward the microword

- **Short constant (mechanism 1).** `spec/nd500-dis.c` line 103-105: mode-class 0 (`0x00-0x3F`)
  is "Constant short" printed as `$%d` of `addr_code & 0x3F` — **unsigned 0-63, no sign bit**.
  So the disassembler reference AND the real B30 microcode both treat `0x33` as `+51`; only the
  functional CpuND500 sign-extends it. For a LOGICAL op that is almost certainly the functional
  bug (see manual-review Q1). CAVEAT: the functional `SignExtendConstant` cites Manual Table 13,
  which is about ARITHMETIC constants - so Table 13 may still be right for +/-/*, and the fix is
  to NOT apply it to logical ops. This nuance is why it is flagged for your review, not auto-fixed.
- **One-operand accumulator (mechanism 2).** The microword executes `X1 := X1 op k` for the
  single-operand +/-/*// forms; the spec's own instruction model has these as accumulator ops.
  The functional handler decodes the single CONSTANT_SHORT operand but does not write the implicit
  destination. Confirming the exact functional line needs an execution trace of the '+' handler
  (not done - avoids touching the other axis). Flagged as manual-review Q2.

**Net:** the finding is NOT "the functional CPU can't decode these" - it decodes them fine. It
is (a) a short-constant sign-extension convention mismatch for the logical-op constant - ISOLATED
2026-07-21: `OR W1 R2` with the SAME values (`0x0C | 0x33 = 0x3F`) AGREES via a register operand
while the constant form `OR W1 0x33` diverges, so the OR operation and its flags are correct and
only the short-constant path over-sign-extends - and
(b) the functional one-operand accumulator arithmetic not writing its implicit destination.
Both are functional-CpuND500 execution-semantics questions; the microword B30 is arithmetically
correct in every case. Adjudication owner: Ronny / the functional-CPU (ND-500) axis.

## How it is locked

`MacroOracleCorpusTests.Corpus_MeasuredOutcomes_AreStable` asserts each case's **measured**
outcome (`ExpectMatch`): the agreeing set must keep agreeing; each open divergence must still
diverge. A fix on either engine that flips an outcome trips the test and forces re-adjudication —
it is a trip-wire, not a verdict.

## Next

1. Adjudicate the 8 (Ronny): is it a functional-decoder gap on the constant-operand accumulator
   opcodes? If so it is a **functional CpuND500** fix, tracked in the ND-500 project — the
   microword side is already correct here.
2. Grow the corpus: memory-operand forms (needs matched memory seeding both sides), more flag
   edges (carry/overflow on ADD, sign on MUL), the branch family (where P *is* the result).
