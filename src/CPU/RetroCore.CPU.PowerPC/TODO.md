# TODO — RetroCore.CPU.PowerPC

```status
package: RetroCore.CPU.PowerPC
phase: done
boots: yes (8-point CPU completion checklist green)
tests: see `dotnet test` + 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

PowerPC CPU emulator. No machine port consumes it yet — kept ready for Mac PowerMac / PReP-class machines.

## Follow-up work (if any)

- Option-E MMU retrofit (if not already done — verify whether `CpuState.Translator` + `PhysicalBus` declared and `MemoryAccess` three-tier dispatch wired, per the SPARC retrofit pattern in commit `5612f450a`).
- First PowerPC machine port (Mac PowerMac G3 candidate?) — would gate this retrofit.


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.PowerPC.
