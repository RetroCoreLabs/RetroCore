# Plan — get the SINTRAN swapper to RUN on the microword CpuND5000UC

**Date:** 2026-07-23
**Goal (definition of done):** `RealSwapper_Start23B_Diagnostic` drives the real carved swapper
through its init and into its steady-state loop (no throw, no spin-dump), with the full unit suite
and the `Sweep_NoRegressionsAgainstBaseline` (~24k-vector) oracle gate green.

**Current wall (verified at HEAD):** macro `CALL` never transfers control (`RouteBranch` handles only
`TBC,NPCREL`, not `TBC,SUBR`), so no stack frame is ever built; the run limps to 46 instrs on
corrupted state and dies at ENTS with `B=0`. Everything below is the ordered path through that wall.

**Ground rules (carried from CLAUDE.md / session-coordination):**
- No LINQ, no copy-paste (reuse/subclass), keep/expand comments, `dotnet format` for whitespace.
- Every code task ends with: full unit suite green AND the oracle sweep gate green. NEVER assume —
  run them.
- Microcode (`MICRO-5800-B30.md` raw decode) is ground truth; functional `CpuND500` is the oracle
  answer key but may over-implement (surface divergences, don't auto-trust).
- Prefer letting the ENTER/RET **microcode** build the frame; add only the missing P/L transfer +
  operand routing, not a hand-coded C# frame (that would duplicate the functional CPU).

---

## Phase 0 — Baseline & instrumentation (no behavior change)
Lock down what "correct" looks like before touching the fetch path.

- **T0.1** Capture a clean baseline: run full suite + oracle sweep at HEAD; record counts/time.
  *Gate:* both green; numbers written into this doc.
- **T0.2** Extend the diagnostic trace to log, per macro instr: opcode, P, Npc, B, L, and (on CALL/
  ENTER/RET) the frame words [B+0],[B+4] and the operand[0] target. No production-code change.
  *Gate:* trace shows the two CALL fall-throughs and the ENTS B=0 throw explicitly.
- **T0.3** Add a focused, skippable unit fixture `CallRetFrameTests` (empty for now) so later tasks
  have a home that is NOT the big sweep.

## Phase 1 — CALL control transfer (`TBC,SUBR`)
Make CALL actually jump and save the link. Smallest coherent step.

- **T1.1** In `RouteBranch` (CpuND5000UC.cs ~478) add a `TBC,SUBR (Tbc==1)` arm on the fetch word
  (`0o646`, G,COOPS): set `Regs.P` = operand[0] resolved target (the ADACT/READ value already decoded
  via the DirectMask allow-list), and set the link register `L` = return address = P after CALL's
  operands. Gate strictly on `Tbc==1` so `TBC,NEXT(0)`/`TBC,NPCREL(3)` are byte-for-byte unchanged.
  *Reference:* oracle `Call.cs` (regs.L = StartAddress+TotalLength; regs.P = resolvedAddress).
- **T1.2** Confirm what the microword model already produces for CALL operand[0] (OcaConst/Dpa vs EA)
  and wire the target from the correct source; add a `CallRetFrameTests` case asserting P jumps to the
  target and L holds the post-operand return address.
  *Gate:* new test green; full suite + oracle sweep green (this is the first fetch-path change — watch
  the sweep closely).
- **T1.3** Re-run the diagnostic. Expected: CALL no longer falls through; execution now enters the
  ENT* entry word of the called routine. Record the new stop point.

## Phase 2 — ENTER frame build (ENTS first, then the family)
Let the entry instruction establish B / PREVB / RETA so subsequent B-relative operands resolve.

- **T2.1** With a correct post-CALL B/L, single-step ENTS (`0o662` → ENT_PARAM `0o4257`) and identify
  exactly which operand-routing or DAC/ADACT step the microword model is missing (the current
  `A,SPEC,DACR`/`EnsureOcaDecoded` B=0 throw). Fix the routing so ENTS's frame writes land.
  *Reference:* frame layout in `Ret.cs` header (PREVB@0, RETA@4, SP@8, AUX@12, N@16, args@20+);
  entry microwords 0o656-0o677.
- **T2.2** Verify the frame in memory after ENTS: [B+0]==old B, [B+4]==L (return addr), new B set.
  Add a `CallRetFrameTests` assertion on the built frame.
  *Gate:* new test green; full suite + oracle sweep green.
- **T2.3** Extend to the rest of the entry family actually reached by the swapper (ENTM/ENTF/ENTSN/
  ENTFN as they surface). Add each only after confirming its microcode path — one at a time.

## Phase 3 — RET / RETK restore (same-domain)
Close the loop so routines return.

- **T3.1** Implement RET/RETK (`0o701/0o702` → RET_1 `0o4406`/RET_2 `0o4407`): P=L=[B+4],
  B=[B+0], clear K — via the microcode path where possible. Same-domain only.
  *Reference:* oracle `Ret.cs` normal-return branch.
- **T3.2** Stack-underflow guard (PREVB==0, no domain to return to) matches oracle behavior.
- **T3.3** `CallRetFrameTests`: CALL→ENTS→…→RET round-trip returns to the exact post-CALL address and
  restores B. *Gate:* new test + full suite + oracle sweep green.
- **T3.4 (deferred sub-task)** Cross-domain RET (PREVB==0/RETA==0 with CAD!=CED) → `PerformDomainReturn`.
  Not needed for the swapper's same-domain init; leave a clearly-marked NotImplemented that throws
  rather than silently mis-returns.

## Phase 4 — Drive the swapper forward to steady state
- **T4.1** Run the diagnostic; fix the next divergence against the oracle (one at a time, each with its
  own gate) until the swapper reaches its main loop / a clean stop.
- **T4.2** Turn the "swapper reaches steady state" checkpoint into a committed regression test.

## Phase 5 — Real octobus boot (separate lane, revisit after Phase 4)
- **T5.1** Re-evaluate the real octobus boot ("The Swapper stopped"): with the microword CPU now able
  to run the swapper, decide whether the octobus path can route the swapper into CpuND5000UC instead of
  the functional CpuND500 that can't run control-store microcode. This is the transport/octobus lane
  and depends on Phases 1-4 landing first.

---

## Sequencing / ownership notes
- Phases 1-4 are the **microword-CPU session's** lane (CpuND5000UC/OperandRouter). Handoff spec:
  `docs\CARVER-REQUEST-CALL-RET-FRAME-2026-07-23.md`.
- Phase 5 is the **octobus/transport** lane.
- Hard dependency chain: T1 → T2 → T3 → T4 → T5. Do not parallelize the fetch-path tasks (T1.1/T2.1/
  T3.1) — each perturbs shared state the oracle sweep guards.
- Risk watch: `RouteBranch` and `EnsureOcaDecoded` are on the per-instruction hot path; the oracle
  sweep is the tripwire for any regression — treat a sweep delta as a stop-and-diagnose, not a rebase.

## References
See `docs\CARVER-REQUEST-CALL-RET-FRAME-2026-07-23.md` for the exact file:line map (RouteBranch,
TBC table, dispatch entry, CALL/RET/ENT microwords, oracle Call.cs/Ret.cs).
