# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added
- `CpuOptions` (`CpuTiming`, `CpuJit`): one way to tell every CPU how to run. A CPU takes it as the last parameter
  of its constructor; `CpuBase.Use` changes it while the CPU stands still. `CpuBase.RunsAs` tells what runs, and in
  `Why` what was asked for and does not run. A missing JIT is no error; a way of counting clocks the CPU does not have is
  one (`CpuTimings`, given to the constructor of `CpuBase`).
- `RecentInstructions`: the list of the last 256 instructions is kept as straight pieces (first address, how many, how
  long), so that generated code can write it too. `CopyRecentPcs` gives the same addresses as before.
  `CpuBase.GeneratedCodeFits` and `IsObservedAtEachInstruction` tell a CPU with generated code whether it may run it.
- `CpuBase.CanRunAhead` and `RunAhead`: many instructions in one call, for a CPU that can. `CpuBase.PrepareToRun` checks
  the options at the start of a run.
- `CpuBase.WatchersChanged`: called when breakpoints, watches or a trace come or go.
- Break points on a physical address and for one program: `CpuBase.PhysicalFetchAddressMask`,
  `TryTranslateFetchForDebugger`, `DebuggerProgramKinds` and `TryGetDebuggerProgram`. A CPU with address translation
  overrides them. They are asked only while such a break point is set.
- `CpuBase.TryGetStackPointer`: where the stack is now, for a debugger that must tell one call of a subroutine from
  another. The default is that the CPU has none that grows down.
- `CpuBase.PassBreakpointHere`: the next run does not stop at the breakpoint the program already stands at.
- `CpuBase.WatchCachedAccesses` tells a debugger, by physical address, of the loads and stores the CPU's cache answers and
  the bus does not see. The default does nothing; the SPARC CPU has it.
- Stops on a register being read or written: `RegisterWatch.Access`. A CPU that overrides
  `RegisterUseBit` and calls `ReportRegisterUse` has them; it is asked only while such a stop is
  set (`RegisterUseWanted`).
- `CpuBase.TryStartAddress` sets the program counter to the start of a loaded program, and refuses an address it cannot hold.
- `CpuBase.HostPaces` (default false): the program that runs the machine holds its speed, so
  `DelayClockSpeedTicks` returns at once. `TurboMode` keeps its meaning: nobody holds the speed.
- `CpuBase.SpeedFactor` (default 1.0): the speed setting reaches the CPU throttle. At 2.0
  `DelayClockSpeedTicks` gives each cycle half the wall time, at 0.5 twice. The guest's own
  cycle counts do not change.
- A debugger that is attached and has nothing to do no longer slows the CPU: `CpuBase` keeps in one
  field whether anything looks at every instruction (a breakpoint, a register watch, a trace, a client
  that wants the recent addresses). `IDebuggerHost.HasBreakpoints` and
  `IDebuggerHost.WantsRecentAddresses` (both true by default) are read when the host is attached and
  after `CpuBase.DebuggerNeedsChanged()`, which a host calls each time one of its answers changes.
  `CpuBase.BreakpointChecksArmed` tells whether a breakpoint or a register watch can stop the CPU.

### Changed
- `CpuBase.Tracer` and `CpuBase.TracingEnabled` are properties. The list of recent addresses
  (`CopyRecentPcs`) is filled only while a client is connected or a breakpoint is set.

### Fixed
- Continue and step from a breakpoint stop now run the instruction under the breakpoint.
  The check stopped the CPU again on the same PC, so the program never moved on unless the
  breakpoint was removed first. `ClearStopMode` after a breakpoint stop lets the first check
  pass that one PC; the breakpoint stays set and fires on the next visit, and a PC changed
  while stopped is checked normally.

### Added
- Register watchpoints (base-classes-only, no per-CPU code): `RegisterWatch` struct +
  `RegisterWatchMode` / `RegisterWatchOp` enums + `RegisterReadAccessor` named delegate.
  `CpuBase.ArmRegisterWatch` / `RemoveRegisterWatch` / `ClearRegisterWatches` /
  `GetArmedRegisterWatches` / `LastRegisterWatchHits`, evaluated by a non-inlined
  `EvaluateRegisterWatches` folded into the existing `CheckBreakpointAndHaltIfHit` seam
  (one predicted-false bool test when no watch is armed — zero hot-path cost otherwise).
  Supports any-change, value-match (`== != < > <= >=`, optional mask) and single-bit
  (`bit N -> 1 / -> 0 / changed`) watches; value-match fires on the edge into the matching
  state. `RegistersBase.TryBuildLiveAccessor` compiles a cached, zero-boxing accessor per
  `[Register]` property for per-instruction sampling.
- Initial package skeleton.
- Runtime enums: `IrqType`, `StopMode`, `BlockingState`, `BreakpointType`.
- `InstructionFlags` + `InstructionFlagsHelper` ported verbatim from `Emulated.HW\Common\CPU\InstructionFlags.cs`.
- `BreakPoint` data class.

### Deferred
- `CpuBase`, `RegistersBase`, `IDisassembler`, `DisassemblyResult`/`DisassemblyResultPool`, `IBreakpointManager`, `AdvancedBreakpoint` — will land when the first native CPU migrates to NuGet layout and the `Emulated.DAP` extraction is complete.
