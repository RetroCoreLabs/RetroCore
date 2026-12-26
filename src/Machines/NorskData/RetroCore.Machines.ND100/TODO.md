# TODO — RetroCore.Machines.ND100

```status
package: RetroCore.Machines.ND100
phase: deferred — briefing not yet written; user's major personal project
boots: no (not started)
tests: —
blocker: CPU.ND100 not yet ported + briefing not yet written + user must inventory the 2500-line legacy MachineND100.cs responsibilities
```

**Status:** Deferred — **BLOCKED on CPU.ND100** and **BRIEFING NOT YET WRITTEN**
**Wave:** 3
**Briefing:** NOT WRITTEN — REQUIRES USER INPUT
**CPU dependency:** `RetroCore.CPU.ND100` ❌ not yet ported
**Owner:** unassigned
**Last update:** 2026-05-17

## Why deferred

Blocked on CPU.ND100. The legacy `Emulated.Machines/ND/ND100/MachineND100.cs` is ~2500 lines and includes ConnectionManager, StorageManager, DAP wiring, terminal multiplexing, NDBus device aggregation — much of which is already factored out into shared packages. The briefing must thoughtfully map "what's legacy-grab-bag" to "what's now a shared package" to avoid pulling 2500 lines forward.

## Quick start when ready

1. Wait for `CPU.ND100`.
2. **User to draft briefing** or authorise an LLM-drafted first pass for review.
3. Inventory the legacy MachineND100's responsibilities and map each to its new home (ConnectionManager / StorageManager / DAP / Machines.Base / etc. are all in NuGet already).
4. Then write the brief.

## Waiting for this port

- ND-100 TCP terminals: a TCP port that gives a TAD login, and the line menu of the shared serial server. Ronny decided 2026-12-09 that both wait for this port. Read `../docs/HANDOFF-ND100-TCP-TERMINALS-2026-12-09.md` first; it carries the rules (never read SINTRAN's tables) and the measurements.
