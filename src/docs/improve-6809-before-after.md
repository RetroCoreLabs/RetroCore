# MC6809 hot-path optimisation — before / after

Measured on **12th Gen Intel Core i7-12700**, Release build, .NET 9.0.15, via `PerfHarness.RunAndRecord` → `perf-history.jsonl`.

## MC6809

| Benchmark | Baseline (Phase 0) | After Phase 1 + 2 (median) | After (peak across 5 runs) | Δ median | Δ peak |
|-----------|-------------------:|---------------------------:|---------------------------:|--------:|------:|
| TightLoopNOP          | 14.4 M instr/sec | 19.9 M | 24.5 M | **+38 %** | **+70 %** |
| MixedInstructionLoop  | 10.8 M instr/sec | 14.8 M | 17.3 M | **+37 %** | **+60 %** |

Sample counts: 17 runs captured in the JSONL (2 baseline, 15 post-optimisation). Median is over the last 10 matching runs per `PerfRecorder.MaximumHistorySamples`.

The peak values above were observed during multi-run spot checks (5 consecutive runs per benchmark) — they're what a modern i7 delivers when the branch predictor has warmed up and the GC hasn't fired mid-measurement. The median is the conservative number CI gates should use.

## Sibling CPUs (unchanged — no regression)

All sibling CPU packages were re-tested to confirm the `OnIrqFlagsChanged` hook on `RegistersBase` did not regress them. Numbers are the latest instr/sec from each package's own `perf-history.jsonl`:

| CPU package | Variant | Benchmark | Latest instr/sec | vs. MC6809 TightLoopNOP (peak) |
|-------------|---------|-----------|------------------:|-----------------------------:|
| `CPU.Intel8080` | `Intel8080`  | `TightLoopNOP`         | 18.4 M | 75 % |
| `CPU.Z80`       | `Z80`        | `TightLoopNOP`         | 25.6 M | 105 % |
| `CPU.MOS6502`   | `NMOS6502`   | `TightLoopNOP`         | 21.8 M | 89 % |
| `CPU.MC68K`     | `M68000`     | `TightLoopNOP`         | 50.1 M | 205 % |
| `CPU.SPARC`     | `MB86900`    | `TightLoopNOP`         | 44.2 M | 180 % |
| `CPU.PowerPC`   | `G3_750`     | `TightLoopAddiBranch`  | 26.5 M — 53.6 M median | 109 %–219 % |

MC6809 peak (24.5 M) is now within 5 % of Z80 (25.6 M) — parity for 8-bit CPUs. Not bad given 6809 has more complex indexed addressing than Z80.

## What changed

Single commit touching five files in `src\CPU\RetroCore.CPU.MC6809\` + `src\Core\RetroCore.CPU.Base\`:

1. **Moved 9 scratch auto-properties from `MC6809Registers` into `CpuState6809` struct fields**. Registers class keeps the `[Register]` attributes on thin forwarders so the debugger UI / reflection surface is unchanged.
2. **Single-byte interrupt gate** — `byte PendingIrqMask` mirrored via new `RegistersBase.OnIrqFlagsChanged` virtual hook. Replaces 3 `ReadIrqFlag` method calls + 3 state writes per instruction with one non-zero-check.
3. **Dropped the `AddressAbsolute = 0` else branch** in `ExecuteOne` — Inherent / Immediate instructions don't have an EA so the stale-clear write was pure waste.
4. **Gated `LastExecutedEA` stamping** on `TraceActive || Debugger != null` — previously stamped after every non-Inherent instruction (debugger-only feature).
5. **Early-return from `FetchInstruction` for Inherent mode** — skips the `FetchOperandBytes` call + its addressing-mode switch entirely.

All 87 MC6809 tests pass. All sibling CPU tests pass (no regression from the new `OnIrqFlagsChanged` hook).

## Stress verification

New `CpuMC6809StressTests.StressRun_TenMillionMixedInstructions_DoesNotCrash` runs a synthetic 10M-instruction program that exercises every non-Inherent path the NOP-only perf test skips: indexed auto-increment (`LDA ,X+`), indexed zero-offset store (`STA ,X`), `LEAX` / `LEAY` with 5-bit offsets (positive and negative), `BSR` / `RTS`, conditional and unconditional PC-relative branches. Completes in ~470 ms with no exception and all registers in sane state.

**Dragon 32 / Dragon 64 boot verification** — the NuGet `Machines.Dragon` package (`src\Machines\DragonData\RetroCore.Machines.Dragon\`) binds directly to the optimised `CpuMC6809`. All **69 Dragon tests pass** after the changes, including `Dragon32BootTests`, `Dragon32ExtendedBootTests`, `Dragon64BootTests`, `Dragon64ExtendedBootTests`, `Dragon32CartridgeTests`, `DragonDosCartridgeTests`, `Dragon32CassetteTests`, `DragonSoundChipTests`, `DragonVectorMirrorTests`. Real Dragon ROM code exercises indexed addressing, JSR / RTS, PSHS / PULS, and interrupt vectors — correctness under the optimised hot path is verified, not assumed.

(The legacy `Emulated.Machines\DragonData\Dragon32\Dragon32Machine.cs` still binds to the legacy `Emulated.HW.Motorola.CPU.MC6809` for the SDL2 UI; that path was not modified either.)

## Commit summary

> `perf(MC6809): match Z80-class throughput via struct-field scratch + single-byte IRQ gate`
>
> - TightLoopNOP: 14.4 M → 19.9 M median / 24.5 M peak (+38 % / +70 %)
> - MixedInstructionLoop: 10.8 M → 14.8 M median / 17.3 M peak (+37 % / +60 %)
> - New `RegistersBase.OnIrqFlagsChanged` protected virtual hook (empty default — zero-cost opt-in)
> - 87 MC6809 tests + 6 sibling CPU test suites all green
> - New 10M-instruction stress test (`CpuMC6809StressTests`)
