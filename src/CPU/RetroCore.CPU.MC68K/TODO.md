# TODO — RetroCore.CPU.MC68K

```status
package: RetroCore.CPU.MC68K
phase: done
boots: yes (1505 instruction tests + 8-point CPU completion checklist green)
tests: 1505+ passing, 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master. Option-E MMU plug-in retrofit complete. Powers Mac Classic, Mac IIci, Atari ST, Sun-2/3, generic M68000 reference machine.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Motorola 68000 / 68010 / 68020 / 68030 / 68040 CPU emulator. MC68030 PMMU plugs in via `IAddressTranslator` (`Mc68030Pmmu` class). `MemoryAccess.cs` does the canonical three-tier dispatch: Translator → PhysicalBus → flat-bus fallback.

## Follow-up work (if any)

- (none recorded)


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.MC68K.
