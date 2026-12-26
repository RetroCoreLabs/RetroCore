# ADR 0001 — Call-stack source of truth

**Status:** Accepted (provisional — will be re-opened when ND-100 / OS-context machines land).
**Date:** 2026-05-22.
**Context:** RetroCore debugger architecture, P2-1 of the DAP integration improvement plan.

## Context

The DAP server needs to render a call stack for the attached CPU. Three architectures could provide it:

- **A. Pure tracker.** The CPU's CALL / RET handlers push and pop a software tracker. The DAP stack trace is whatever the tracker holds.
- **B. Hybrid.** The tracker is the primary source; when the tracker has no history (mid-execution attach) the debugger walks the actual stack-frame chain in machine memory.
- **C. Real unwinder.** The DAP stack is always reconstructed from emulator memory + ABI knowledge. The tracker becomes an audit trail, not a source of truth.

Today the RetroCore stack uses **option A** end-to-end. Every concrete CPU's CALL / RET / RST / BSR / JSR / RTI handler issues `_cpu.CallStack?.OnCall(callerPc, targetPc, returnPc)` or `OnReturn(toPc)`. `DapDebugSession.HandleStackTrace` reads `m.Cpu.CallStack.GetFrames()` directly (see P0-3's fix). There is no memory unwind path.

## Tradeoffs

| Aspect | A — Pure tracker | B — Hybrid | C — Real unwinder |
|---|---|---|---|
| Synchronous CALL/RET code | Works perfectly. | Works perfectly. | Works (assuming ABI is encoded). |
| Mid-execution debugger attach | Stack appears empty until the CPU runs through enough RETs. | Falls back to memory walk → can show real frames immediately. | Always works. |
| OS context switches (SINTRAN MON, BIOS calls that bypass CALL) | **Broken** — tracker has no record of the transition. | Memory walk recovers as long as the OS leaves a frame trail. | Recovers — ABI knowledge required. |
| Coroutines / fibers / setjmp-longjmp | **Stale frames.** | Same — memory walk can pick up the new context. | Always current. |
| Interrupt entries / nested IRQ | Depends on whether the CPU's interrupt-entry handler also calls `OnCall`. Today our four hooked CPUs do NOT (see P1-3 TODO). | Memory walk discovers the IRQ frame even without tracker hooks. | Always current. |
| Implementation cost (per CPU port) | Already done for Intel8080, Z80, MOS6502, MC6809. ~10 lines per CALL/RET handler. | Same tracker hooks + memory-walk ABI per CPU (~50-200 lines). | Pure memory walk + ABI (~100-400 lines per CPU); tracker still useful for accuracy comparison. |
| Implementation cost (DAP server) | Done. | Add `tracker.SeedFromMemory(...)` helper invoked at attach time. | Replace `HandleStackTrace` with `unwinder.Walk(...)`. |
| Cross-CPU debugger UI | Uniform — same `GetFrames()` API. | Uniform if hybrid logic lives behind `ICallStackTracker`. | Per-CPU unwinder; consistent API via `IFrameUnwinder`. |
| Tests today | Cover pure-tracker path (23 DAP integration tests, all green). | Mid-attach test not yet written (P2-2). | Not applicable. |

## Decision

**Stay on A — Pure tracker — for now, with two exits planned.**

1. **The tracker is the source of truth for DAP stack-trace responses.** `DapDebugSession.HandleStackTrace` reads `m.Cpu.CallStack.GetFrames()` directly; the session no longer holds a separate `_callStack` from which DAP responses are drawn (fixed in P0-3).
2. **When the next machine that needs OS-context support lands** (likely ND-100 with SINTRAN, or any Mac/Sun with kernel-mode context switches), we promote to **B — Hybrid**:
   - Add `ICallStackTracker.SeedFromMemory(uint sp, ABI abi)` (default impl: throw `NotSupportedException`).
   - Implement on `CallStackTracker` only for CPUs whose ABI we can encode (RISC and orthogonal CPUs are easiest; CISCs with variable frame layouts later).
   - `MachineBase.AttachDebugger` calls `SeedFromMemory` after wiring the tracker if the CPU's `ABI` property is non-null.
3. **C is deferred indefinitely.** A pure memory unwinder requires per-CPU + per-OS ABI definitions that we have no need for in the foreseeable porting wave (Tiki-100, Apple I/II, C64 family, Dragon — all synchronous CALL/RET).

## Consequences

- **Today's tests are correct under option A** — every test holds CALL/RET symmetry. The 23 DAP integration tests, the perf gates, and the unit tests all stay green.
- **Documentation:** `CallStackTracker.OnCall` xmldoc must call out that the tracker is the canonical source and that OS-context jumps will drift until B lands. Done in P0-1's doc updates.
- **Tests we owe before claiming production-grade:**
  - **P2-2** — mid-execution attach behaviour test. Currently the tracker stays empty until the CPU returns to a previously-seen depth. Pin this with an explicit test so the regression is obvious if hybrid mode breaks it.
  - **P1-3** — interrupt-flow tests. The four hooked CPUs do NOT currently invoke `OnCall` from their interrupt-entry handlers; an IRQ that enters via a non-CALL path is invisible to the tracker. Tests pin the today-incorrect behaviour and document the gap.
- **No code changes required by this ADR.** It exists to make the choice explicit so the next CPU porter knows where the rails are.

## Open follow-ups

- Write `DOCS/ADR/0003-callstack-hybrid-mode.md` when the first OS-aware machine is queued.
- Add `ICallStackTracker.Capabilities` so consumers can distinguish "tracker-only" from "tracker + memory unwind" at runtime without trial-and-error.
