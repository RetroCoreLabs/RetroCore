# TODO — RetroCore.Machines.PDP11

```status
package: RetroCore.Machines.PDP11
phase: deferred — briefing not yet written
boots: no (not started)
tests: —
blocker: CPU.PDP11 not yet ported + briefing not yet written + user variant scope decision needed
```

**Status:** Deferred — **BLOCKED on CPU.PDP11** and **BRIEFING NOT YET WRITTEN**
**Wave:** 3
**Briefing:** NOT WRITTEN
**CPU dependency:** `RetroCore.CPU.PDP11` ❌ not yet ported
**Owner:** unassigned
**Last update:** 2026-05-17

## Why deferred

Blocked on CPU.PDP11. User asked to defer to last wave.

## Quick start when ready

1. Wait for `CPU.PDP11` to be on master.
2. Decide machine variant: 11/03, 11/40, 11/70 — each has different memory map and peripheral set.
3. Survey `Emulated.Machines/Digital/PDP11/` for legacy shape.
4. Write briefing.
5. UniBus / QBus device wiring is similar to SystemBus + chip pattern but with more historical baggage; brief carefully.
