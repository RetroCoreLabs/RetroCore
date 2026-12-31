# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added
- A break point can be on a physical address, on one processor of the machine and in one program:
  `[processor/][space:]address[@level][#program]`, or the same in fields. The answer says what was set. What the
  processor cannot do is refused with the reason.
- One connection for all processors of a machine: each is a thread. A processor with a port of its own stays there.
- `listProcessors`.
- A data break point on a physical address (`phys:`) also stops at an access the cache of the CPU answers, where the CPU
  reports it: the SPARC machines do.
- A data break point on a register can wait for a use: access type `read` or `readWrite`, or the
  condition `written` for every write. `dataBreakpointInfo` offers `read` where the CPU reports it.
  Access type `write` keeps its meaning, the value changes.
- `launch` takes Motorola S-record and Intel HEX files on every machine. With `textStart` the file is plain bytes for
  that address and starts there.
- Source lines, for every CPU whose symbols have line numbers: `setBreakpoints` places a breakpoint on a
  line (or on the next line with code, up to ten lines down), a stack frame carries its file and line,
  and `loadedSources` and `breakpointLocations` answer from the symbols. A line that cannot be placed
  comes back unverified with the reason.

### Changed
- An attached session without a client and without breakpoints costs the CPU next to nothing.
  `DapDebugSession.HasClient` tells whether somebody may be debugging. The recent addresses are kept
  from the moment a client connects, or while there is a breakpoint.
- `source` gives the text of a file the loaded symbols name, or says why it cannot. It gave an empty text.
- A `launch` whose program file is refused says why, when the machine tells.
- `setInstructionBreakpoints` no longer removes breakpoints set by `setFunctionBreakpoints`. An address
  that more than one list names keeps its breakpoint until the last of them lets go.

### Fixed
- The activity log names registers as the debugger shows them (`A` on the ND-100, not `A_Current`).
- A register is changed by the name it is shown under. `setVariable` and `cpu.reg.set` looked for the name
  in the program code, so A, D, T, L, X and B of the ND-100 could not be changed.
- `listDataBreakpoints` lists the memory breakpoints by number. Before, the order changed when one was taken away.
- `listDataBreakpoints` gives each entry also as `setDataBreakpoints` takes it (`dataBreakpoint`), and a
  data id can be a range, `0x2000..0x20FF`. Before, the command `watch.set` read the earlier ones back
  from the texts of the answer: a physical one came back as an address of the program, and a range and a
  register watch were lost.
- A breakpoint stop on a segmented CPU (the x86) now names its breakpoint, and stack frame 0 is
  the instruction's linear address. The session took both from `CpuRegisters.PC`, which on the
  x86 is the 16-bit IP, while breakpoints are kept by `CpuBase.BreakpointAddress` (the linear
  address of CS:IP), so the stop carried no breakpoint id and frame 0 showed the IP. Both now use
  `BreakpointAddress`, which equals PC on every other CPU. Pinned by
  `SegmentedCpuBreakpointAddressTests` (two tests, both fail on the old code). Still open
: `goto` writes its target into PC.

### Added
- `DapDebugSession.HasBreakpoints`: true while the breakpoint table holds an entry. With the
  RISC-V decoded runs, a session with no breakpoint no longer costs a table lookup per
  instruction. `RiscVBootSpeedTests` (first 2 billion instructions), session attached against no
  session, each pair from one run: 68.9 against 87.2 million instructions per second with the
  lookup, 91.8 against 95.4 without it.
- Register watchpoints over DAP. `dataBreakpointInfo` on a register variable now returns a
  `reg:NAME` dataId; `setDataBreakpoints` recognises that prefix and arms a CPU register
  watch (instead of a memory watchpoint) with an optional condition. `TryParseRegisterCondition`
  is the single source of truth for the condition grammar: empty (any change),
  `== 0x50000204` / `!= N` / `< N` / `> N` / `<= N` / `>= N`, masked `& 0xFF == 0x42`, and
  bit forms `bit 27 -> 1` / `bit 27 -> 0` / `bit 27 changed`. Firing emits a `stopped` event
  with reason `dataBreakpoint` and the armed watch id; `setDataBreakpoints` re-arms the full
  set each call; armed watches appear in the data-breakpoint list. (See
  `DapDebugSession.RegisterWatch.cs`.)
- Initial package skeleton
