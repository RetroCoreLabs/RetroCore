# TODO — RetroCore.CPU.PDP11

```status
package: RetroCore.CPU.PDP11
phase: deferred — briefing not yet written
boots: N/A (CPU package, not started)
tests: —
blocker: User scope decision (which PDP-11 variants) + briefing must be written
```

**Status:** Deferred — **BRIEFING NOT YET WRITTEN**
**Wave:** 3 (last)
**Briefing:** NOT WRITTEN — needs user input or survey-first pass
**Blocks:** Machines.PDP11
**Owner:** unassigned
**Last update:** 2026-05-17

## Why deferred

PDP-11 is a non-trivial CPU port: orthogonal ISA, multiple variants (LSI-11, 11/40, 11/70...), UniBus + QBus topologies, MMU. The legacy emulator has invested significantly in this code path. User has requested this be last.

## Quick start when ready

1. User decides scope: which PDP-11 variant(s) to support (recommend 11/70 + LSI-11 covers most software).
2. Survey `Emulated.HW/DEC/CPU/PDP11/` for the legacy implementation shape.
3. Decide MMU coverage: 16-bit no-MMU model first, then 22-bit MMU as a follow-up?
4. Write briefing per the Wave 2 CPU briefing templates (RV32I / 8086) once they exist as references.
5. Option E ready from day 1.


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.PDP11.
