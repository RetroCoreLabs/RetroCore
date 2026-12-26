# TODO — RetroCore.CPU.Z80

```status
package: RetroCore.CPU.Z80
phase: done
boots: yes (8-point CPU completion checklist green)
tests: see `dotnet test` + 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master. Powers `Machines.CpmZ80`, `Machines.Tiki100`, the upcoming `Machines.ZXSpectrum` port, and the Z80 half of `Machines.C128`.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Zilog Z80 CPU emulator. Prefix tables (CB / DD / ED / FD), IM 0 / 1 / 2 interrupt modes, contended memory (Spectrum-specific — see ZX Spectrum briefing for what's deferred).

## Follow-up work (if any)

- (none recorded)
