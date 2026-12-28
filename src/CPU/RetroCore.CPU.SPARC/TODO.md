# TODO — RetroCore.CPU.SPARC

```status
package: RetroCore.CPU.SPARC
phase: done
boots: yes (397 tests passing; 8-point CPU completion checklist green; Option-E retrofit landed in commit 5612f450a)
tests: 397 passing + 1M-instruction perf gate in `perf/perf-history.jsonl`
blocker: —
```

**Status:** Done — on master. Option-E plug-in surface retrofitted (commit `5612f450a`): `CpuState.Translator` + `PhysicalBus` declared, `MemoryAccess.cs` does the three-tier dispatch (Translator → PhysicalBus → flat-bus fallback) using `cpu.ActiveASI` as the side-channel. Powers `Machines.Sun4c` + `Machines.Sun4m`.
**Wave:** Already done
**Briefing:** —
**Owner:** —
**Last update:** 2026-05-17

SPARC CPU emulator. Variants: MB86900 (v7), CY7C601 (v8), STP1030/STP1031 (v9). Normal data/instruction accesses (ASI 0x08-0x0B) flow through `Translator`; alt-space accesses (LDA/STA with explicit ASI ∈ {0x02 system-bypass, 0x03 segmap, 0x04 pagemap, 0x06 segmap-flush, ...}) flow through `cpu.Bus` and are dispatched by `ActiveASI` to the MMU's ASI-aware chip surface — see updated Sun-4c briefing for the design rationale.

## Follow-up work (if any)

### Instruction timing (`SparcTiming.cs`)

`SPARCCpu.Timing` picks the cycle costs `ExecuteOne` returns. `L64801` has a table (LSI Logic
L64801 data sheet, Table 2.2; tests in `SparcTimingTests`), and so has `CY7C601` (Cypress SPARC
RISC User's Guide, Table 2-17 and chapter 3; tests in `Cy7C601TimingTests`; which register of a
load double interlocks is not in that guide, rd + 1 is charged as on the L64801). Open:

- The V9 parts have no cycle table, so they stay at one cycle per instruction. Each needs its own
  data sheet first. The MB86901 has the counts of the L64801 (Product Description 1988, Table 3.2).
- `MicroSparc2` takes the typical count of Table 7 for every floating-point operation, and does not
  count the clock for an annulled SAVE or RESTORE behind a folded branch.
- The cost of a trap entry other than a taken Ticc is not in the L64801 sheet; every trap entry is
  charged the Ticc figure (4). The FPU's own time (FHOLD) is not counted.
- The compiled-out `CYCLE_ACCURATE` paths count a taken branch as 2 and an untaken one as 1, the
  opposite of the L64801 sheet, and count nothing else. They have no stated source.

### Performance improvement — PhysIndex branchless register access (planned, not started)

**Plan:** `docs\perf-imporvement.md` (full path: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\docs\perf-imporvement.md`)

Replaces the 3-branch + modulo `ReadReg` / `WriteReg` hot path with a precomputed `PhysIndex[32]` lookup table in `CpuState`. Table is rebuilt only on CWP change (already funnelled through `UpdateWindowBase` / `UpdateWindowBase64`). Expected gain **+10–15 %** on ALU-heavy workloads. Three phases: (0) add `TightLoopALU` perf benchmark + record baseline; (1) add `PhysIndex` field + rebuild plumbing (dead); (2) switch `ReadReg` / `WriteReg` to PhysIndex lookup. Each phase is a single commit. See plan §1 for ranked list of remaining performance levers (#1 PC/NPC reconciliation, #2 lazy PSR/ICC sync, #3 cached ASI, #5 predecoded basic-block cache).

**Pre-flight note:** the current `TightLoopNOP` benchmark performs zero register accesses (NOP encoding short-circuits on `rd=0`), so phase 0 (new `TightLoopALU` benchmark) is mandatory before #4 can be measured.

### BCC bare-metal validation harness (planned, not started)

**Plan:** `docs\sparc-validation.md` (full path: `E:\Dev\Repos\Ronny\RetroCore\src\CPU\RetroCore.CPU.SPARC\docs\sparc-validation.md`)

Adds a second validation tier: compiler-built SPARC V8 bare-metal programs executed end-to-end on the emulator. Complements the existing 926 hand-written instruction tests by exercising compiler-emitted instruction sequences (delay slots, register-window pressure from real call/return chains, leaf-vs-non-leaf, etc.).

**Toolchain:** Debian `gcc-sparc64-linux-gnu` in Docker (`-m32 -mcpu=v8 -nostdlib -ffreestanding -static`). No external download dependency. Reproducible from `FROM debian:bookworm`.

**Pass/fail convention:** test exits via `ta 0` with exit code in `%g1`. `0` = pass, nonzero = `__LINE__` of failing `CHECK` macro.

**Note on initial premise:** user originally requested porting "QEMU `tests/tcg/sparc32`". Verified against `gitlab.com/qemu-project/qemu` — that directory does not exist in upstream QEMU. Decision: hand-curated suite we own instead. See §3 of the plan doc for the full source-suite comparison.

**Phases:**

- [ ] **Phase 1 — Foundation.** New project `src\CPU\RetroCore.CPU.SPARC.BccTests` with `BccTestBus` + `BccElfLoader` + `BccTestRunner` + 1 trivial "empty main → exit 0" smoke test. Dockerfile + Makefile + `crt0.S` + `link.ld` + `check.h`. Validates the full pipeline.
- [ ] **Phase 2 — ALU suite.** `add_sub_flags.c`, `shift_edge.S`, `register_windows.S`.
- [ ] **Phase 3 — Trap suite.** `ticc_all_conditions.S` (all 16 Ticc conditions), `window_overflow.S` (TT=0x05), `window_underflow.S` (TT=0x06), `div_zero.S` (TT=0x2A).
- [ ] **Phase 4 — Mul/div suite.** `mulscc_long.S`, `umul_smul_y.S`, `udiv_sdiv_corners.c` (`INT_MIN / -1`, etc.).
- [ ] **Phase 5 — Docs + memory record + PORT-STATUS sync.** README in the new package, memory record `nuget_sparc_bcc_validation.md`, `pwsh src\eng\scripts\sync-port-status.ps1`.
- [ ] **Phase 6 — FP / FPU suite. DEFERRED.** Single/double `fadd`/`fsub`/`fmul`/`fdiv`, NaN propagation, FSR `cexc`/`aexc`/`fcc` bits, `fcmp{s,d}` ICC update, IEEE-754 rounding modes.

**Pre-flight verification before Phase 1:**

```powershell
docker run --rm debian:bookworm bash -c "apt-get update -qq && apt-get install -y -qq gcc-sparc64-linux-gnu && sparc64-linux-gnu-gcc -m32 -mcpu=v8 --version"
```

If that prints a gcc banner, the plan is executable as-is.

**Possible future work (separately tracked, not in scope of this plan):**

- gem5 SPARC `tests/test-progs/` supplement (BSD-licensed, if hand-curated coverage shows gaps).
- Differential testing vs QEMU `qemu-sparc` under linux-user (random instruction streams, register-state diff).
- Switch to genuine Gaisler BCC toolchain (Option B in the plan doc) if the Linux-targeted cross-gcc shows ABI quirks.


## CallStackTracker wiring (deferred)

The CPU does not yet call `_cpu.CallStack?.OnCall(...)` / `OnReturn(...)` in its CALL/RET-equivalent handlers. The interface and tracker are live in `RetroCore.Debugger.Symbols.CallStackTracker` — see how Intel8080 / Z80 / MOS6502 / MC6809 are wired for the pattern. Without this hook DAP stack-trace + step-out are empty for CPU.SPARC.
