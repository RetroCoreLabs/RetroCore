# ND-5000 Microword Completion Plan — cheap, correct, phased (2026-07-22)

## The one idea that makes this cheap

`JsonVectorSweepTests` is a **free oracle**: it grades the microword against 24k functional
golden vectors with **zero AI**. So the only expensive thing is *deriving* a fix (reading microcode +
manual). Verification, regression-catching, and "did it generalise?" are all free (`dotnet test`).

**Rule of thumb:** AI is allowed to (1) reverse-engineer a feature ONCE and (2) implement it. Everything
after that — running the sweep, reading the delta, bumping the baseline, confirming siblings — is done by
*you* running `dotnet test`, not by burning AI turns.

Baseline today: **match 2503 · diverge 1538 · unsupported 19687 · 0 crashes.**

---

## Focus 1 — get it working & correct: phases by ROI (highest first)

| Phase | Target | Vectors unlocked | Effort | Notes |
|---|---|---|---|---|
| **P0** | Fast per-family sweep filter | — | tiny | Makes the free loop run in *seconds* per family instead of 5 min. Do first. |
| **P1** | Subtract/compare **C (carry/borrow) flag** | ~600+ diverges | **tiny** | Register results are already correct — this is likely ONE polarity fix. Best ROI/effort. |
| **P2** | **2-byte opcode decode** (`0xFC/FD/FE`) | **~17,574 (74%)** | medium | Single biggest coverage win. One decoder + dispatch-table change. |
| **P3** | **COMP routing** → `COMPF@002143` / `COMPD@002147` | compare family (~500) | small-med | Remap dispatch + a compare-only AAP path (sets flags, no dest write). |
| **P4** | Unimplemented operand/status selects | chunks | small each | `ST,ACCA`, `A,ALU,REG37`, data-type-7 mem, `A,SPEC,LA`, `A,PXBM`, `COND,IRALT`. Mechanical once one is done. |
| **P5** | `IndexOutOfRangeException` (108) | 108 | small | A real crash bug; localise via the histogram. |
| **P6** | Divide normalize + transcendentals | ~500 | **blocked/hard** | DIVF/DIVD reciprocal gap needs a hardware trace; sin/cos/exp/log are series. Defer. |

### Per-phase subtask template (keeps AI scope tight)
1. **[smart model, 1 short session]** RE the feature from the microcode listing + manual → write the
   finding to memory/docs so it's never re-derived.
2. **[any model]** Implement exactly that — no exploring.
3. **[NO AI — you]** Run the fast family sweep; check the match/diverge delta.
4. **[NO AI — you]** Run the full sweep at phase end; bump `BaselineMatch`/`BaselineDiverge`.
5. **[cheap model]** Update known-open test expectations + memory, commit.

---

## Focus 2 — use less AI

1. **The sweep is the oracle, not the AI.** You run `dotnet test --filter Sweep`; paste back only the
   `TOTAL:` line + the histogram delta. Never make AI watch a 5-min run.
2. **P0 fast filter** → iterate a single family in seconds. Cheap loop = fewer AI turns spent waiting.
3. **Batch by pattern.** Fix ONE opcode of a class; let the sweep confirm all siblings match. Don't feed
   each opcode to AI.
4. **Cache every RE finding** in `memory/nd5000-instruction-oracle.md`. No paying twice to understand the
   same microcode.
5. **Commit at each green phase** so rollback is free and AI never re-reasons a working state.
6. **Tight prompts.** "Implement 2-byte dispatch, decoder logic is X" — not "look into improving coverage."

---

## Model recommendation

| Work | Model | Why |
|---|---|---|
| RE/design of a NEW feature (P1 convention, P2 decoder, P3 routing) — first pass only | **Opus 4.8** or **Sonnet 5** | Needs microcode + manual reasoning; a wrong RE here is expensive downstream. |
| Implement a derived pattern, fix test expectations, bump baselines, triage histogram, apply to sibling opcodes | **Haiku 4.5** (cheap) | The sweep checks correctness mechanically, so a cheap model is safe here. |

**Bottom line:** with this plan the expensive model is needed only for the *first* RE pass of P1/P2/P3
(a handful of short sessions). A **cheap model (Haiku) + the free sweep** can carry P4, P5, the sibling
fan-out of P1/P2, and all the mechanical upkeep. That's where the savings are.

Suggested order: **P0 → P1 (tiny proof the loop works) → P2 (biggest win) → P3 → P4/P5**, defer P6.
