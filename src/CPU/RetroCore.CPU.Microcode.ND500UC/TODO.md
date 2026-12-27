# TODO — RetroCore.CPU.Microcode.ND500UC

```status
package: RetroCore.CPU.Microcode.ND500UC
phase: deferred — briefing not yet written; user's design space
boots: N/A (CPU package, not started)
tests: —
blocker: REQUIRES USER INPUT — domain loading + big-endian + ND-100 coordination are user-owned architectural decisions
```

**Status:** Deferred — **BRIEFING NOT YET WRITTEN**
**Wave:** 3 (last)
**Briefing:** NOT WRITTEN — REQUIRES USER INPUT
**Blocks:** Machines.ND500
**Owner:** unassigned
**Last update:** 2026-05-17

## Why deferred

ND-500 is a 32-bit big-endian Norsk Data successor to the ND-100, sharing significant architectural DNA but with a different instruction set, wider registers, and a domain-loading mechanism that the user has documented extensively in `DOCS/ND500_*` files. User has explicit ownership of this CPU's design space — briefing must be a collaboration.

## Quick start when ready

1. User to draft briefing OR authorise LLM first pass.
2. Coordinate with CPU.ND100 (shared NDBus, shared peripheral chips).
3. Key references already in DOCS/:
   - `DOCS/ND500_DOMAIN_LOADING_GUIDE.md`
   - `DOCS/ND500_DOMAIN_NAMING_AND_ARCHITECTURE.md`
   - `DOCS/ND500_DOM_LOADING_JOURNEY.md`
   - `DOCS/ND500_INSTRUCTION_VARIANTS.md`
4. Reminder from CLAUDE.md: **ND-500 is big-endian** — propagate this everywhere.


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.ND500.
