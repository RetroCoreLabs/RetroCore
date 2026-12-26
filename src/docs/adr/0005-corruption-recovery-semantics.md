# ADR 0005 — Corruption recovery semantics

**Status:** Proposed.
**Date:** 2026-05-22.
**Context:** ChatGPT round-5 critique on the DAP integration report: ADR 0003
documents that the tracker survives corrupted returns without crashing, and
that a future frame-integrity marker will *signal* the divergence — but
neither ADR 0003 nor the existing tests define **what the debugger should do
once the marker fires**. The divergence-pinning test (P0-7 round-4 addition)
proves the gap exists; this ADR proposes recovery semantics.

## Context

When `tracker.expectedReturnPc != silicon-popped PC` (the marker condition
in ADR 0003), six actions are possible. None of them is obviously right;
each is a different UX/correctness trade-off:

1. **Mark frame corrupted.** Keep the frame in the list with a
   `presentationHint: "subtle"` and a diagnostic in `Name`
   ("MAIN ⚠ stack-corrupted"). User keeps the frame visible, knows it's
   stale.
2. **Poison the entire unwind chain.** Mark every frame from the corrupted
   one upward as `subtle`. Pessimistic — if frame N is corrupted, frames
   N+1..top are unknowable too.
3. **Downgrade confidence numerically.** Add a `confidence: 0.0..1.0` field
   to `CallStackFrame`; render in the UI as a colour gradient. Fine-grained
   but no IDE actually reads it.
4. **Invalidate stepOut.** Mark `GetStepOutTarget()` as unreliable; refuse
   the DAP `stepOut` request with `"corrupted-return: not implementable"`.
5. **Memory-walk repair.** Read silicon SP, walk the stack reading
   bytes, attempt to reconstruct a new frame list. Heuristic — works for
   compiler-emitted prologues, fails on hand-written assembly.
6. **Hybrid reconstruction.** Combine: keep tracker frames for the
   uncorrupted prefix, then memory-walk the rest. Best correctness but
   most code.

## Decision (proposed)

Default to **option 1 (mark frame corrupted)** plus **option 4 (invalidate
stepOut)** for the corrupted frame. Concrete behaviour:

```text
When OnReturn detects mismatch:
    silicon_popped_pc = read_actual_return_pc()
    if silicon_popped_pc != frame.expectedReturnPc:
        frame.IntegrityState = CorruptedReturn
        frame.ActualReturnPc = silicon_popped_pc
        emit DAP `output` event:
            category: "stderr"
            output: "Stack frame {name}: tracker expected RET to $XXXX,
                     silicon resumed at $YYYY. Stack chain may be unreliable
                     from here onward."
        # Don't poison ancestor frames (ADR 0005 deliberately rejects option 2).
        # Don't decorate as untrustworthy beyond this frame (option 3 too granular).
```

For DAP surface rendering:

```text
StackFrame.Name = "{symbolic-name} ⚠ tracker-divergence"
StackFrame.PresentationHint = "subtle"
StackFrame.PresentationHint also disables "Step out" for this frame
   via the moduleId field (DAP convention).
```

For `GetStepOutTarget(ContextId)`:

```text
if any frame in the active context has IntegrityState == CorruptedReturn:
    return null               # the IDE then greys out the stepOut button
else:
    return deepest frame's returnPc
```

### Why this combination

- **Option 1 alone** would let the user click stepOut on a corrupted frame
  and land somewhere unexpected. Bad UX.
- **Option 4 alone** would silently refuse stepOut without explaining why.
  Worse UX.
- **Option 2 (poison ancestors)** is too pessimistic. Corrupting frame N's
  return doesn't necessarily corrupt frame N+1; the user should still be
  able to inspect what's above.
- **Option 3 (numeric confidence)** is fine-grained but no IDE consumes
  it. Adding a field nothing reads is dead code.
- **Option 5 (memory-walk)** is option-1's hybrid-mode counterpart from
  ADR 0001 — a separate concern, deferred until the unwinder lands.
- **Option 6 (hybrid)** combines 1+5; defer until 5 ships.

### Non-decision

- **Automatic repair attempts.** This ADR does NOT propose that the
  debugger silently fix a corrupted return chain. If the user wants
  resync, they detach + re-attach (which clears the tracker per ADR 0001).
- **Multi-context interaction.** If a context-tagged tracker (ADR 0004)
  sees corruption in context A while context B is uncorrupted, only A's
  frames get the marker. The marker is per-frame, not per-tracker.
- **Severity levels.** "Mismatch" is binary today. A future refinement
  could distinguish "PC differs by 1 byte" (likely 6502 PC-1 mishandling)
  from "PC differs by 0x1000" (likely full corruption), but this ADR
  treats all mismatches identically.

## Consequences

- **`CallStackFrame` gains two fields.** `IntegrityState` (enum:
  `Verified` / `CorruptedReturn` / `Unverifiable`) and `ActualReturnPc`
  (`uint?`). Both default to `Verified` / `null` so existing tests are
  unaffected.
- **`OnReturn` does one extra read.** Per RET, the tracker must read 2
  bytes from the silicon stack at `SP+0..SP+1` (or `SP-2..SP-1` depending
  on push direction) to compare against `expectedReturnPc`. Cost: one
  extra `ISystemBus.ReadMemory16` per RET. Acceptable — RET is not
  dispatched at megahertz.
- **DAP `output` events become routine.** A debugger session with a
  hand-coded program that manipulates SP intentionally (Z-machine-style
  threaded interpreters, Forth) will emit divergence messages constantly.
  Users will need a way to silence them — add a setting
  `"retrocore.dap.suppressDivergenceWarnings"` in v2.
- **`stepOut` becomes context-dependent.** When the user clicks Step Out
  on a frame in a corrupted chain, the button does nothing visibly (DAP
  greys it out) — the IDE shows a tooltip with the divergence diagnostic.
  Better than landing wrong.
- **Tests gain a follow-up.** P2-7's adversarial composition fixture
  gets extended to assert the marker fires (when the marker ships).

## Migration plan (when the time comes)

1. Add `IntegrityState` enum + `ActualReturnPc` field to `CallStackFrame`.
2. Implement the SP-read comparison in `CallStackTracker.OnReturn`.
   Defaults: `Verified` on match, `CorruptedReturn` on mismatch.
3. Wire the DAP output-event emission in `DapDebugSession`.
4. Extend `GetStepOutTarget` to return `null` when the active context
   contains any corrupted frame.
5. Add to the DAP test suite: a fixture that triggers corruption and
   asserts (a) the marker fires, (b) the DAP frame surface shows the
   `subtle` hint, (c) stepOut is greyed out.
6. Backfill ADR 0003 with a "Status: superseded by ADR 0005" note when
   this ships.

## Open questions

1. **What if `ActualReturnPc` happens to also be a valid PC in the same
   function?** Then the corruption is benign — the program still executes
   correctly. Marking the frame `subtle` would be over-eager. Recommend
   marker fires regardless (false positives are recoverable, false
   negatives lose user trust).
2. **What if the corruption was deliberate (trampoline / jump table
   dispatch)?** This is real firmware. Should the marker support a
   "this code is known to do this" suppression list? Maybe — defer to
   the v2 setting `"retrocore.dap.suppressDivergenceFor": ["0x0030"]`.
3. **Does the marker apply to interrupt-pushed returns?** Yes —
   `OnCall(callerPc, vector, returnPc)` from CheckForInterrupt records
   `expectedReturnPc`; if a handler corrupts that, the IRET pop triggers
   the marker. Consistent with the linear-call case.

## References

- `ADR 0001` — pure-tracker source of truth.
- `ADR 0002` — Frame quadruple contract (`expectedReturnPc` adds to the quadruple as a 5th field).
- `ADR 0003` — corruption robustness (this ADR refines the recovery semantics it deferred).
- `ADR 0004` — multi-context tracker (marker is per-frame, applies within a context).
- ChatGPT round-5 review (2026-05-22), item #4 "no partial unwind corruption recovery model exists".
