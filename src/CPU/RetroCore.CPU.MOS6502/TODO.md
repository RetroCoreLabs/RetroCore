# TODO — RetroCore.CPU.MOS6502

```status
package: RetroCore.CPU.MOS6502
phase: done
boots: yes (8-point CPU completion checklist green)
tests: see `dotnet test` + 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master. Powers Apple I, Apple II, Dragon... wait no, Dragon is 6809. MOS6502 powers Apple I, Apple II. The 65xx family also powers (or will power) the upcoming C64, VIC-20, C128, BBC Micro ports.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

MOS 6502 CPU emulator (NMOS variant). Open question for the C64/Vic20/C128 wave: should the MOS6510 (6502 with on-chip I/O port for C64 PLA bank-switching) be a sibling CPU package, or a 6502 variant via `CpuLevel`? See `Machines.C64/TODO.md` honest unknowns and the C64 briefing.

## Follow-up work (if any)

- MOS6510 variant decision (see above) — relevant when the C64 porting agent starts.
