# ADR 0003 — Corrupted-return robustness vs correctness visibility

**Status:** Accepted.
**Date:** 2026-05-22.
**Context:** Round-3 ChatGPT critique on the DAP integration report: the corrupted-return-address test ([`Cpu8080DapCorruptedReturnTests`](../../src/CPU/RetroCore.CPU.Intel8080/tests/DapIntegration/Cpu8080DapCorruptedReturnTests.cs)) demonstrates the tracker survives a program that hand-edits a pushed return PC mid-frame, but it doesn't visibly *signal* that the silicon and the tracker have diverged. ChatGPT correctly noted that "robustness without a visibility marker just means the debugger lies confidently when the corruption is real."

## Context

CALL/JSR pushes a return PC onto the silicon stack. A pathological (or compromised) program can:

1. Overwrite the pushed bytes via a direct STA / `MOV M, A` to the stack-page address.
2. Adjust SP arbitrarily (LXI SP / LDS / TXS).
3. Push fake frames manually and RTS into them.

The tracker has no insight into raw stack writes — only into the CALL / RET instruction stream — so its view of the call stack and the silicon's view of the return chain can drift the moment a program writes directly to the stack pages.

### Current behaviour (validated in `Cpu8080DapCorruptedReturnTests`)

- Tracker depth and frame contents stay consistent with the **CALL/RET history**, not with what's on the silicon stack.
- A RET that pops a corrupted PC fires `tracker.OnReturn` exactly once and depth drops by 1 — same as a normal RET. The tracker doesn't know the bytes were tampered with.
- DAP `stackTrace` therefore reports the **tracker's** view, which after the corruption stops matching what the CPU will actually do next.

### What the test currently asserts

- The CPU resumes at the corrupted target (proves silicon-side path works).
- The tracker drained cleanly (proves no exception, no infinite loop, no spurious depth).

### What the test does NOT yet assert

- That the debugger surface has flagged "the tracker and the silicon stack have diverged".

## Decision

Accept the current trade-off **for now**: optimise for robustness (no exceptions, no infinite loops, no spurious depth) over correctness visibility (no inline diff between tracker and silicon).

Rationale:

- 99% of real programs don't corrupt their own return frames; paying a per-RET silicon-stack readback cost would slow every debugger session.
- The corrupted case is recoverable today — the debugger keeps running, the IDE call stack is just wrong until the program returns to a known PC.
- A visibility marker is a strictly-additive future change: nothing in the current contract precludes it.

### Future direction: frame-integrity marker

When a future iteration prioritises correctness visibility, add a **frame-integrity check** that runs at RET-time:

```text
Per-frame on push (OnCall):
    record frame.expectedReturnPc      # what tracker pushed
    record frame.expectedSpAtPop       # SP value silicon should have when RET fires
    optional: record frame.returnBytesSnapshot  # hash of the bytes at SP..SP+1 at push time

Per-frame on pop (OnReturn):
    read the bytes the silicon is about to (or just did) pop
    if popped != frame.expectedReturnPc OR sp != frame.expectedSpAtPop:
        emit a DAP `output` event:
            category: "stderr"
            output: "Stack frame N: tracker expected RET to $XXXX, silicon will resume at $YYYY"
        mark the frame `presentationHint: "subtle"` so the IDE renders it dimmed
        DO NOT throw — robustness still wins on the unhappy path.
```

Cost when no corruption: one ushort compare per RET. Cost on corruption: one DAP output message + one extra hint field on the frame surface. Both are negligible.

Why we're not building it now:

1. No production user has hit this scenario.
2. It needs an IDE that respects `presentationHint: "subtle"` to be useful; not all of them do.
3. It widens the tracker's API surface (CallStackFrame gains `ExpectedReturnPc` / `ExpectedSpAtPop`). That's a cross-cutting change worth bundling with the broader DAP improvements when there's concrete demand.

### Test follow-up (covered by P2-7)

Adversarial composition tests (corrupted-return-during-nested-unwind, IRQ-during-corrupted-unwind, self-modifying-return-multiple) are tracked separately under P2-7. Those exercise the *robustness* aspect of the current contract. When the frame-integrity marker lands, the same tests get extended to also assert the marker fires.

## Consequences

- **Today:** corrupted-return tests prove robustness only; the report explicitly calls out that the tracker now describes the CALL/RET history, not the silicon's resume chain. A future ADR addendum will note when the integrity marker ships.
- **IDE behaviour today:** an IDE attached to a program that corrupts its own stack will see a stack-trace surface that diverges from what the CPU does on resume. The IDE won't crash; it just lies. The user notices when their breakpoints in the "wrong" function don't fire.
- **No back-compat constraint:** the integrity marker is additive — old IDEs ignore the `output` event and the `presentationHint`; new IDEs render dimmed frames + a diagnostic.

## References

- [`ADR 0001 — Call-stack source of truth`](0001-call-stack-source-of-truth.md): pure-tracker decision; this ADR refines its visibility contract.
- [`ADR 0002 — DAP frame semantics`](0002-dap-frame-semantics.md): the Frame quadruple — the integrity marker reads `expectedReturnPc` against the silicon-popped value at RET time.
- `Cpu8080DapCorruptedReturnTests`: today's robustness test.
- P2-7 / P0-7: adversarial composition + tracker-attachment tests that pin the current contract.
