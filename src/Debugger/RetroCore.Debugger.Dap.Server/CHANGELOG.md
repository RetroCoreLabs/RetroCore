# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added
- `launch` with `stopOnEntry` lets a machine that starts its programs itself (`IProgramStartAddress`, the C64) start the
  program, and stops at its first instruction. Before, the machine stood in its ROM and the program was not started.
- A number can be written with a D at the end for ten-based, `66D`, as well as `D66`: addresses, conditions, values.
- A data break point can be for a chip that reads or writes memory by itself: `VIC-II/phys:0x0400` on a C64, or
  `any/phys:0x0400` for everybody. Without a name the processor alone counts. The stop names the chip.
- A break point can be on a physical address, on one processor of the machine and in one program:
  `[processor/][space:]address[@level][#program]`, or the same in fields. The answer says what was set. What the
  processor cannot do is refused with the reason.
- One connection for all processors of a machine: each is a thread. A processor with a port of its own stays there.
- `listProcessors`.
- `IDapMachineHost` (`DapDebugSession.MachineHost`): the program that runs the machine lets a request work while the
  machine stands between two slices. Without one the caller makes sure that the machine does not run during a request.
- Steps by source line. `next` and `stepIn` run to another line when the symbols have lines and the client does not ask
  for `granularity` `instruction`. Step in goes into a subroutine only when that has source.
- `DapDebugSession.StepOver`, `StepIn` and `StepOut`, for a debugger window in the same program.
- `initialize` announces what already worked: function, conditional and hit-count breakpoints, log points, evaluate for
  hovers, and `exceptionInfo`.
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
- A step while the machine runs is refused, with the reason. It was accepted and told as `stopped` while the machine ran on.
- `stepOut` with no known call is refused, with the reason. It told a stop without having moved.
- A step over or out ends in the frame it belongs to, also when the subroutine calls itself, and its stop names no breakpoint.
- A program started with `launch` waits for `configurationDone`, so that breakpoints on its first instructions are met.
- `dataBreakpointInfo` gives no data id for a name that is no register and no address. It gave one for any text.
- Each connection has its own queue. A client that does not read loses output lines, and is told how many, but no answer
  and no other event; the machine waits one second for it, and then no longer until it has caught up.
- A breakpoint's log message is written at most 100 times a second. The next line, or the next stop, says how many were left out.
- An attached session without a client and without breakpoints costs the CPU next to nothing.
  `DapDebugSession.HasClient` tells whether somebody may be debugging. The recent addresses are kept
  from the moment a client connects, or while there is a breakpoint.
- `source` gives the text of a file the loaded symbols name, or says why it cannot. It gave an empty text.
- A `launch` whose program file is refused says why, when the machine tells.
- `setInstructionBreakpoints` no longer removes breakpoints set by `setFunctionBreakpoints`. An address
  that more than one list names keeps its breakpoint until the last of them lets go.

### Fixed
- A step over a call, a step out and a step by source line that is under way ends when the client that asked for it goes,
  with a `disconnect` or without a word. Before, the machine stopped at the end of it with nobody there to let it run
  again. The step of another client, or of the debugger window in the same program, goes on.
- Step over a call, and step out, did not end after a pause: the machine stayed held.
- `stackTrace` failed now and then while the machine ran, because the call list changed under it.
- The answer to a request comes before the events it causes: `initialized` came before the answer to `initialize`.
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
