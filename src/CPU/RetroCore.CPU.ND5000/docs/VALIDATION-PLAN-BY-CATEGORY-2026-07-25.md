# ND-5000 microword validation — divergence analysis & category plan

**Date:** 2026-07-25
**Source data:** `Sweep_AllGoldenVectors_Report` (microword B30 vs executed-functional golden vectors,
`Emulated.Tests.ND500/TestData/JsonTests/*.json`). Current totals:

```
TOTAL: match=10864   diverge=2406   unsupported=10890
```

- **match** — microword result == golden (validated).
- **diverge** — microword RAN the instruction but produced a wrong register/flag.
- **unsupported** — microword THREW (a microengine feature/opcode is not implemented), so the
  instruction never completed.

**Central insight (drives the whole plan):** neither the 2406 nor the 10890 is thousands of
independent instruction bugs. Each is a SMALL number of shared ROOT CAUSES, each spanning hundreds of
vectors. Fix one root cause → a whole cluster flips to match at once. So we validate *by category*,
not per-instruction.

---

## A. DIVERGE buckets (2406) — ran, wrong result

Grouped by the failing signature (from the per-file table + per-case diff dumper):

| # | Category | Vectors | Signature | Root cause | Fix side | Risk |
|---|----------|--------:|-----------|-----------|----------|------|
| D1 | **Packed-BCD (Z + engine)** | **1368** | `Z=1!=0` (result 0 — but see caveat) | padd/paddr/psub/psubr/pmpy/pmpyr (216 ea) + ppack/ppackr (36 ea). **RE-TRIAGED 2026-07-25 (traced):** NOT a simple ST,SAVA miss. The digit loop @022326 NEVER runs in the emulator (PADD retires in ~20 ticks via a short path). The only status-save reached is word 020534 `ALU,A A,BM00 ST,SAVA`, and it correctly gives MZro=0 because **BM00 = `1<<0` = 1, not 0** (the earlier "saves zero-result status" reading was WRONG). Result is 0 only because the operands are 0. **Corpus is degenerate — every packed operand is 0**, so it cannot tell "Z-flag bug" from "engine unimplemented". NEXT: generate NON-ZERO packed vectors; if the RESULT diverges too, the packed digit engine is unimplemented (large); if only Z, adjudicate whether packed-zero→Z=1 (manual 17.2 says yes) vs the microword's short path | microword (bigger than thought) | **med→high** |
| D2 | **ND float/double codec** | **~470** | value + Z/S differ | `__div_` F/D (104), `COMPARE_test` float (104), `FLOAT_MATH` transcendentals (~236), `__add_`/`__sub_` D (8+8), `neg` F 0.0 (2). Functional uses a lossy IEEE round-trip (`ND500Float/Double.ToIeee754→op→FromIeee754`) + mishandles the D `A:E` word order; microword does native ND arithmetic | **functional** (build native ND float math, mirror Nd100FloatMath) | high |
| D3 | **Special-register MOVE flags** | **380** | Z/S differ | `MOVE_{cad_=,hl=_,ll=_,st1=_,tha=_}` (76 ea): move-FROM reads HL/ST1/THA/LL/CAD from the DOMAIN TABLE (DIT) or the status word, which the sweep harness doesn't seed. TOS/PS/CED/CAD move-FROM already fixed (commit 3b3cfcb8c) | harness seed + DIT model | med |
| D4 | **Bit-field extract (getbf)** | **96** | field=0 vs real | `GET_BIT_F` mask+shift loop (GETBFBY @000474→…) returns 0; same family as `A,PXBM` bit-address extraction the `>>3` scaling discards | microword | med |
| D5 | **comp2 (two-operand compare)** | **36** | flags differ | entry 164/162; also a generator gap (can't assemble `<op>,<op>`) | microword + generator | med |
| D6 | ~~**scpuno (CPU number)**~~ **DONE** | ~~36~~ | ~~stores 0 vs 0x0A~~ | **CLEARED 2026-07-25 (commit 69abd5cf8):** was a STALE golden (stored 0x0A/Z=0); microword already stored 0/Z=1 matching current functional. Regen + nd500x merge + manual test. Gate 10900/2370 | done | — |
| D7 | **sub-word COMP carry** | **28** | `C=0!=1` | BY/H comp: microword does `B-A` on the FULL 32-bit reg; functional byte/half-masks the reg first. Only bites dirty-high-bit registers | microword ALU-input mask | high |
| D8 | **tset (invalid operand)** | **18** | reg set vs unchanged | register TSET should IOS-trap (needs memory operand); neither core traps, they disagree | both cores + generator | low |
| D9 | **neg F 0.0** | **2** | +0.0 vs -0.0 | `NEG_F @003244` XORs the sign bit; microword emits +0.0 | microword | low |
| D10 | **pcomp** | **2** | Z differ | packed compare (small) | microword | low |

---

## B. UNSUPPORTED buckets (10890) — threw, feature missing

Grouped by the throw reason (report's "Unsupported reason histogram" + per-opcode breakdown). Each row
is ONE microengine feature; the count is how many corpus vectors it blocks:

| # | Feature that throws | Vectors | What it is | Notes |
|---|--------------------|--------:|-----------|-------|
| U1 | **`G,OPSTRD` IDU fetch (P5)** | **~2376** | second string-operand specifier (11+ CS addrs, 216 ea) | known-open; STRING family. Biggest single unlock |
| U2 | **`TESTOBJ=38` test condition** | **1020** | object/descriptor tag test | drives op176661/176662/176574/… (two-byte pages) |
| U3 | **"did not retire within 4096 microwords" (parked CS 103)** | **1001** | microword HANGS (infinite loop / missing exit) on op177770/177166/… | **real bug cluster** — needs step-trace per opcode; not just "not implemented" |
| U4 | **`ST,ACCA` / `ST,ACCF` status op** | **828** | accumulate-status (float accumulate) | op260/176424/176430 + axi F/D |
| U5 | **Data type 7 memory access** | **718** | datatype-7 mem access not modeled | op176667/176673/… + `272` |
| U6 | **`A,ALU,REG37` (A-side operand)** | **608** | the known REG37 A-side OR-pipeline gap | also drives D3-style flags elsewhere; op177134=120 leads |
| U7 | **`G,DIR1` / `G,DIR2` IDU fetch (P5)** | **460 + 320 = 780** | direct IDU fetch-control modes | op176455/176456/176462/… |
| U8 | **Opcode-0 / unmapped 2-byte opcodes** | **~850** | microword ran into an OPERAND byte as an opcode (P=…1002/FC4) or a genuinely unmapped 2-byte opcode (176572) | dispatch-map / multi-byte decode gaps |
| U9 | **`D,ALU,REG37` (D-side)** | **204** | REG37 D-side operand delivery | pairs with U6 |
| U10 | **`IndexOutOfRangeException`** | **192** | out-of-bounds CRASH — **RE-TRIAGED 2026-07-25** | It's the **frame family**: op334=INIT(0xDC,36), op337=ENTM(0xDF,36), op271=JUMPS(0xB9,12), op177114-117=ENT*-page 0xFE4C-4F(108). Microcode crashes in the unmodeled DAC/frame path (same territory as the deferred real-ENTS work). WORSE: the functional GOLDENS for these are ALSO garbage (JUMPS final pc=0xB9DE0000 embeds the opcode byte; INIT final b=0xC2000004 embeds an operand byte) — the answer key is unreliable. So this needs BOTH the microword crash-fix/frame stand-in extension (INIT/ENTM/JUMPS mirror Init.cs/Entm.cs/Jumps.cs) AND golden re-adjudication. NOT a quick win. Cleanest sub-piece: JUMPS = `P=operand[0]` (trivial) once the golden is regenerated |
| — | (F/D MUL, F/D DIV double dispatch) | 288+288 | `__mul_`/`__div_` D-double not dispatched | overlaps D2/U-decode |

> Counts are approximate where a feature spans many CS addresses; the report's per-opcode breakdown
> pins the exact dispatch rows for each.

---

## C. Prioritised waves (max vectors cleared per unit risk)

Ordered by *payoff ÷ risk*, and by unblocking-order (some features gate others):

**WAVE 1 — cheap, low-risk, high-count (do first):**
1. **D1 Packed-BCD Z flag (1368)** — single microword fix (land `ST,SAVA` Z in the packed delivery
   path). Highest payoff of any single item. ALSO needs better vectors (all-zero operands today — add
   non-zero packed operands per the align-3-cores rule).
2. **D6 scpuno (36)** + **D3 harness-seedable slice** — config/harness only.
3. **D9 neg-F 0.0 (2), D10 pcomp (2)** — tiny microword fixes.

**WAVE 2 — big unsupported unlocks (one feature each, hundreds of vectors):**
4. **U1 `G,OPSTRD` (~2376)** — implement the second string-operand specifier. Biggest single unlock;
   STRING family. Needs the ND-05.022.1 string-operand rules + `ALTEN`/ALT-prefix.
5. **U6 + U9 REG37 A-side & D-side (812)** — the OR-pipeline operand delivery; also fixes D3-style
   special-move flags. A focused OperandRouter/OR-logic effort.
6. **U4 `ST,ACCA`/`ST,ACCF` (828)** + **U5 datatype-7 (718)** — status-accumulate + datatype-7 mem.

**WAVE 3 — real bugs (must fix, count secondary):**
7. **U10 IndexOutOfRange (192)** and **U3 park-at-CS-103 hangs (1001)** — these are CRASHES/HANGS, not
   "not yet implemented". Step-trace the leading opcodes (U3: op177770 etc.). Fix regardless of payoff;
   they can mask other results.

**WAVE 4 — the large careful efforts (schedule deliberately):**
8. **D2 ND float/double codec (~470)** — native ND float math (avoid the IEEE round-trip; fix `A:E`
   word order). LARGE + RISKY (616+ add/sub already match — must not break them). Derive from the ND
   float-format spec + microword; do NOT guess. Highest-value *functional* fix; unlocks the float
   cluster (D2 + parts of U4/U5).
9. **U2 TESTOBJ=38 (1020), U7 G,DIR1/DIR2 (780), U8 opcode-decode (850)** — IDU/decode microengine
   features; each a bounded but non-trivial build.

**WAVE 5 — low value / edge:**
10. **D4 getbf (96), D5 comp2 (36), D7 sub-word comp carry (28), D8 tset (18)** — small, some risky
    (D7 ALU-input masking), some need generator work (D5/D8).

---

## D. Testing discipline (build coverage AS WE GO — validation + regression)

For EVERY category we touch, the same loop (this is now mandatory, not optional):

1. **Diagnose** with `Sweep_DumpOneFileDiffs` (`$env:ND5000_DIFF_FILE=<name>`) — get the exact
   per-case diff before changing anything. TRY the obvious functional/golden fix and MEASURE first
   (the RDUS lesson: the empirical sweep adjudicates faster than reading microcode by hand).
2. **Adjudicate** the divergence against microcode (authoritative) + manual + nd500x. Surface both
   states to Ronny when the three disagree; never auto-trust one core.
3. **Fix the wrong core** (microword / functional / harness — whichever the adjudication indicts).
4. **Regenerate the golden** for that mnemonic (dual-writer `ND500_REGEN_MNEMONIC`, or the dedicated
   `Generate_<MN>_Tests` for two-operand families the dual-writer can't assemble).
5. **Add a manual-validated per-instruction test** (per `feedback_manual_validated_instruction_tests`):
   hard-assert the MANUAL-derived flags/outputs (one case per allowed flag + boundary inputs), NOT
   just cross-engine agreement. This is the *validation* proof and the *regression* lock in one.
6. **Align all 3 cores** (`feedback_align_3cores_and_update_json_corpus`): C# functional, nd500x C
   (additive-merge via `~/nd500merge/merge_golden.py`, run `ctest -R instruction_validation`), and the
   microword — plus regen/extend the JSON corpus with VALID (non-degenerate) vectors. Several categories
   above (D1 packed-BCD all-zero, tset) have WEAK corpus coverage that must be strengthened here.
7. **Re-run the gate** `Sweep_NoRegressionsAgainstBaseline` and TIGHTEN the baseline
   (`BaselineMatch`/`BaselineDiverge` in `JsonVectorSweepTests.cs`) to lock the gain — a category is
   not "done" until the baseline moves and the full ND5000 suite (currently 276/277) stays green.
8. **Commit** the exact files only (shared-tree hygiene), update
   `[[project_nd5000_validation_roadmap]]` with the result + any newly-characterised deep item.

**Report gap to fix early:** `Sweep_AllGoldenVectors_Report` hides fully-unsupported files
(`if (m + dv > 0)` at line 680), so whole undispatched families are invisible in the per-file table —
only the reason histogram reveals them. Consider printing a second "fully-unsupported files" section so
the STRING/two-byte-page families are visible per-file, not just per-reason.

---

## E. One-line summary for the loop

Validate BY CATEGORY. 2406 diverges = ~10 root causes; 10890 unsupported = ~10 missing microengine
features. Biggest single wins: **D1 packed-BCD Z (1368, low risk)**, **U1 G,OPSTRD (~2376)**,
**D2 native ND float codec (~470, high risk)**. Every fix ships with a manual-validated per-instruction
test + 3-core corpus alignment + a tightened regression baseline.
