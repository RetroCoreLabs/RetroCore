# TODO — RetroCore.CPU.MC6809

```status
package: RetroCore.CPU.MC6809
phase: done
boots: yes (8-point CPU completion checklist green)
tests: see `dotnet test` + 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master. Powers `Machines.Dragon` (Dragon 32 + 64).
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Motorola 6809 CPU emulator. Big-endian 8-bit with 16-bit accumulator (D = A:B), indexed addressing with auto-inc/dec, and a Direct Page register that biases zero-page addressing.

## Follow-up work (if any)

- (none recorded)
