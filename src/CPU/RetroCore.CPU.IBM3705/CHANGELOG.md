# Changelog

## Unreleased

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU counts its clocks from a table (`Normal`) and
  has no JIT.
- `IIbm3705LevelTwoAdapters`: adapters with a scanner hear when program level 2 is entered.
- IPL: `InstallBootstrap`, phases 1 to 3 by `BeginIpl` (a halfword a cycle by cycle steal), Output X'79' 0.2 and
  the automatic IPL after a CCU check, the DIAGNOSTIC CONTROL switch; loud without read-only storage.
- `CycleStealWriteByte`, `IdleCycles` and `SkipIdleCycles`; `NotBuilt` is public for the adapters.

- First version: the IBM 3704/3705 central control unit: 51 instructions, five program levels, program
  and CCU checks, storage protection, interval timer, CRC, cycle utilization counter, cycle steal,
  disassembler and the instruction times of GC30-3004-6 figure 4-1.
