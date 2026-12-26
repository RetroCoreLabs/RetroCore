# TODO — RetroCore.CPU.ND100

```status
package: RetroCore.CPU.ND100
phase: deferred — briefing not yet written; user's major personal project
boots: N/A (CPU package, not started)
tests: —
blocker: REQUIRES USER INPUT — architectural decisions (PIL filtering, per-PIL page tables, IDENT instruction) need user authoring of the briefing
```

**Status:** Deferred — **BRIEFING NOT YET WRITTEN**
**Wave:** 3 (last)
**Briefing:** NOT WRITTEN — **REQUIRES USER INPUT** (user's major personal project; intimate domain knowledge needed)
**Blocks:** Machines.ND100
**Owner:** unassigned
**Last update:** 2026-05-17

## Why deferred

ND-100 is Ronny's deepest, oldest, most personal emulation project. The legacy code (`Emulated.HW/ND/CPU/ND100/` + 2500-line `Emulated.Machines/ND/ND100/`) has significant architectural opinions baked in (per-PIL page tables, IDENT instruction, custom interrupt levels) that don't map cleanly to the existing CpuBase pattern without explicit guidance. The briefing must be written collaboratively with the user — not unilaterally by an LLM.

## Quick start when ready

1. **User to draft briefing** OR explicitly authorise an LLM to draft a first pass for user review.
2. Key architectural questions to resolve before code:
   - PIL filtering on watchpoints — landed (Phase 3 Option E); briefing must show how to plug Nd100WatchpointManager.
   - Per-PIL page tables — IAddressTranslator with PIL as side-channel? Verify the interface accommodates it.
   - IDENT instruction → device callback pattern (already exists in legacy `Emulated.Machines/Sun/Sun3/MachineSun3.cs` analogue).
   - ND-100 big-endian word access — straightforward.
3. Once briefing lands, this section becomes the standard Wave-2-style template.

## Reference reading (for the eventual brief author)

- `Emulated.HW/ND/CPU/ND100/` (legacy CPU implementation)
- `Emulated.Machines/ND/ND100/` (legacy machine)
- Skills: `nd100-asm`, `nd100-c`, `nd100-debug`, `nd100-ghidra`, `nd100-symbols`, `nd100-bsd`
- Memory: any `feedback_*` entries that mention ND-100


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.ND100.
