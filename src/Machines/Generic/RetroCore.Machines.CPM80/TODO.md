# TODO — RetroCore.Machines.CPM80

```status
package: RetroCore.Machines.CPM80
phase: done
boots: yes (runs Zork I/II/III verified)
tests: see `dotnet test`
blocker: —
```

**Status:** Done — on master, regression gate met (interactive CP/M with 23 BDOS functions, Zork trilogy plays).
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Canonical CP/M-80 reference machine (Intel 8080). Interactive console needs THREE callbacks (blocking provider + non-blocking peek + idle yield) — see memory `cpm80_machine_complete.md`. Cpm80Runner tool at `src\Apps\Cpm80Runner` has canonical wiring.

## Follow-up work (if any)

- (none recorded)
