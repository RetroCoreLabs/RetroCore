# TODO — RetroCore.Machines.ND500

```status
package: RetroCore.Machines.ND500
phase: deferred — briefing not yet written; user's design space
boots: no (not started)
tests: —
blocker: CPU.ND500 not yet ported + briefing not yet written
```

**Status:** Deferred — **BLOCKED on CPU.ND500** and **BRIEFING NOT YET WRITTEN**
**Wave:** 3
**Briefing:** NOT WRITTEN — REQUIRES USER INPUT
**CPU dependency:** `RetroCore.CPU.ND500` ❌ not yet ported
**Owner:** unassigned
**Last update:** 2026-05-17

## Why deferred

Blocked on CPU.ND500. Domain loading and big-endian semantics are user-owned architectural decisions.

## Quick start when ready

1. Wait for `CPU.ND500`.
2. User to draft briefing or authorise LLM first pass.
3. Coordinate with `Machines.ND100` — shared peripherals, shared NDBus, possibly shared `MachinesNdShared` base class? Decide.
4. Reminder: **ND-500 is big-endian** — propagate everywhere.
