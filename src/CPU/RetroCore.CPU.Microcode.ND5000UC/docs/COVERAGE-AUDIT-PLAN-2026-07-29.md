# ND-5000 Instruction Coverage Audit — No-Blind-Spots Plan (2026-07-29)

**Full path:** `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.Microcode.ND5000UC\docs\COVERAGE-AUDIT-PLAN-2026-07-29.md`

## Goal

Prove — not assume — that every ND-5000 macro instruction and every one of its
type/addressing variants is tested with edge cases, before/after register+memory
state, all four status bits (Z/S/C/O) in **both** polarities, and both positive
and *negative* (illegal-operand / trap / overflow) inputs. Close every blind spot
or record it explicitly.

## The structural blind spot (why the big sweep is not enough)

`JsonVectorSweepTests` runs all 27,767 golden vectors through the microword
`CpuND5000UC` and diffs against the recorded `final` state. But **every golden was
generated FROM the functional `CpuND500`**. So the sweep only catches
*microword-vs-functional* disagreement. When a bug lives in BOTH cores (or the
functional core is simply wrong), the golden moves with it and the sweep is
**blind by construction** — this already bit us on SMOVE Z-flag, string stride,
st1, getbf, comp2, etc. (see the baseline log in `JsonVectorSweepTests.cs`).

**Therefore the anti-blind-spot requirement is: every instruction+variant needs an
INDEPENDENT, manual-derived hard-assert test** (values taken from the ND-500
Reference Manual / Microprogram Guide / real B30 microcode / nd500x — NOT from the
functional core), per `feedback_manual_validated_instruction_tests`.

## Phase 0 — Enumeration (DONE)

`docs\COVERAGE-AUDIT-MATRIX.json` — built deterministically by
`scripts\build-coverage-matrix.ps1` from the real corpus. Per file, per
leading-opcode variant it records case counts and, from the golden `final.st`,
which of Z/C/S/O are ever SET and ever CLEAR. Baseline gap map:

| Signal | Count |
|---|---|
| Total corpus files | 189 |
| Total cases | 27,767 |
| Total opcode-variants | 703 |
| Variants exercising ≥1 status bit in only ONE polarity | 697 / 703 |
| Files with NO negative/illegal-input cases (name heuristic) | 186 / 189 |
| Files with NO trap/overflow cases (name heuristic) | 187 / 189 |
| Files that never exercise a memory operand | 84 / 189 |

(Status-bit "one polarity" over-counts O, which is legitimately 0 for many
instructions — the agents adjudicate which are real gaps.)

## Phase 1 — Per-category audit (agent-driven, by category, prioritized)

One agent per corpus category. Priority order (highest risk first):
**FLOAT → ARITHMETIC → STRING → bitfield → COMPARE → SHIFT → LOGICAL → MOVE →
BRANCH → CALL → SYSTEM → CONTROL → IO.**

| Category | Files | Variants | Cases |
|---|---|---|---|
| ARITHMETIC | 23 | 168 | 6089 |
| FLOAT | 15 | 109 | 672 |
| SYSTEM | 35 | 104 | 4248 |
| MOVE | 36 | 100 | 4174 |
| LOGICAL | 5 | 53 | 1445 |
| bitfield | 7 | 40 | 1170 |
| COMPARE | 5 | 35 | 1397 |
| STRING | 18 | 33 | 5352 |
| BRANCH | 19 | 27 | 1416 |
| CALL | 13 | 13 | 512 |
| CONTROL | 9 | 11 | 104 |
| SHIFT | 3 | 9 | 972 |
| IO | 1 | 1 | 216 |

Each agent, for its category, must (no cheating, no skipping, no assuming):
1. For each variant, check the matrix flags against the ND-500 manual / Microprogram
   Guide / B30 microcode / nd500x for what the correct behaviour + status bits are.
2. Identify concrete gaps: missing edge inputs (min/max/zero/sign/boundary),
   missing status-bit polarity, missing memory-operand form, missing negative/trap
   case.
3. Write **one new manual-derived hard-assert test file** for the category
   (its OWN file — no shared-file edits) that pins the manual-authoritative values.
4. Emit a matrix-update patch JSON (`docs\coverage-patches\<CATEGORY>.json`) setting
   per-variant `adjudication` (VERIFIED / BLIND-SPOT / OPEN), `independentManualTest`
   (the new test's method name), and `notes`.
5. Report corpus/generator additions needed (does NOT edit the shared generator
   `TestND500_GenerateComprehensiveTests.cs` concurrently — those are applied serially).

## Phase 2 — Merge + corpus additions (serial, mine)

Merge the per-category patch JSONs into the master matrix. Apply the requested
corpus/edge-case additions to the generator serially (one file, no races), regen,
re-run the sweep, record deltas in the `JsonVectorSweepTests` baseline log.

## Phase 3 — Enforcement script (anti-cheat)

`scripts\validate-coverage-matrix.ps1` fails CI-style if:
- the matrix is stale vs the corpus (auto signals re-derived and compared), or
- any variant marked `adjudication=VERIFIED` names an `independentManualTest`
  method that does **not exist** in the ND5000 `tests\` source.

This makes "done" un-fakeable: a VERIFIED row must point at a real, compiled test.

## Rules (binding)

No LINQ/foreach hot-path; manual-derived tests hard-assert MANUAL values (not
cross-engine agreement); align all 3 cores + regen corpus for any behaviour change;
shared-tree hygiene (stage exact paths, never `-A`); no assistant mention in commits;
always run the tests, never assume.
