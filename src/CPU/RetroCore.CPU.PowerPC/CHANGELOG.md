# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## Unreleased

### Added

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. Every instruction counts one clock (`Fast`), and there is
  no JIT.

### Changed

- One package, `RetroCore.CPU.PowerPC`; the id `RetroCore.CPU.PowerPC.Fast` is gone. The build that counts clocks is not
  finished and is not packed.

## [0.2.0] - 2026-04-16

### Changed (RetroCore.* NuGet foundation migration)
- **`PowerPCCpu` now inherits from `RetroCore.CPU.Base.CpuBase`.** Constructor
  passes the system bus via `: base(bus)`; `Reset` is an `override` and calls `base.Reset()`
  to clear base-level `StopMode` / `TotalCycles` / IRQ latch.
- **Hot-path methods remain non-virtual** (`ExecuteOne`, `ExecuteMany`, `FetchInstruction`,
  flag helpers) so JIT keeps inlining through them. `CpuBase` intentionally declares no
  abstract execute method. See PACKAGE-STANDARD.md §6.9.
- **Project references swapped** from `Emulated.HW` + `Emulated.Lib` to
  `RetroCore.Abstractions` + `RetroCore.Common` +
  `RetroCore.CPU.Base`. The package no longer drags in the 500+ file
  monorepo monolith.
- **`TestBus` updated** to the new `ISystemBus` shape — named bus-event delegates
  (`MemoryAccessedHandler`, `IOAccessedHandler`, `IOPortLogHandler`, `CartridgeChangedHandler`)
  replacing the old `EventHandler<MemoryAccessEventArgs>` / `Action<>` signatures; concrete
  `MemoryStreamer` replaced with the `IMemoryStreamer` interface.

### Added
- **`PowerPCRegisters : RegistersBase`** — debugger/UI view over the live `CpuState` struct.
  Covers PC, PPC, IR, MSR, CR, FPSCR, all 32 GPRs, LR, CTR, SDR1, SPRG0-3, TBL, TBU, DEC,
  PVR, XER components (SO/OV/CA/byte-count), SRR0, SRR1, DAR, DSISR. FPR display is
  deferred until `RegistersBase` supports 64-bit register metadata. `CpuBase.CpuRegisters`
  is wired in both public constructors.
- **`CpuBaseInheritanceTests`** asserts `cpu is CpuBase`, `Bus` reflects constructor arg,
  `Reset` clears base state, `CpuRegisters` is a `PowerPCRegisters : RegistersBase`,
  reflection discovers registers across all five groups (Core/GPR/SPR/XER/Exception),
  layout is ordered correctly, and property reads reflect live `CpuState`.
- **`OneMillionInstructionsPerfTests`** — PACKAGE-STANDARD.md §7.1 performance gate.
  Runs a 2-instruction tight loop (`addi r3,r3,1; b -4`) for exactly 1,000,000
  `ExecuteOne` calls and reports instructions/sec.

### Performance baseline (2026-04-16)
- `1,000,000 instructions in ~16 ms = ~61M instr/sec (~16 ns/instr)` on the
  development machine after the CpuBase inheritance landed. The >1M/sec floor in
  the perf test provides the regression gate.

### Test count
- 226 tests pass (218 pre-existing + 4 inheritance + 4 registers + 1 perf-gate).
