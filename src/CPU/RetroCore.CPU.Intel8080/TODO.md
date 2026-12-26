# TODO — RetroCore.CPU.Intel8080

```status
package: RetroCore.CPU.Intel8080
phase: done
boots: yes (8-point CPU completion checklist green)
tests: see `dotnet test` + 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master. Canonical example of the dual register surface (mutable struct + [Register]-decorated property wrappers): +66% dispatch throughput vs scattered auto-properties (22.3M → 37.1M instr/sec Release).
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

Intel 8080 CPU emulator. Foundation for the `Machines.Generic8080` and `Machines.CPM80` reference machines. Reference pattern for new CPU ports (per `retrocore-cpu-porting` skill).

## Follow-up work (if any)

- (none recorded)
