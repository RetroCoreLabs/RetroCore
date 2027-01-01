# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU counts its clocks from a table (`Normal`) and
  has no JIT.

### Changed

- The clock states are written new, by kind of instruction, from Intel's MCS-80/85 Family User's Manual (January 1983) and 8080 Microcomputer Systems User's Manual (September 1975). The ten opcodes Intel leaves out of the 8085 have Tundra's counts; the twelve it leaves out of the 8080 take those of the instruction they act as, which is worked out and not documented.

### Fixed

- 8085: DSUB, ARHL, RDEL, LDHI and LDSI did nothing, SHLX ran RET, LHLX ran CALL, and JNUI and JUI jumped to address 0. They do what the CA80C85B data sheet (Newbridge Microsystems, 1989, page 9-15) says, with their operand bytes, and the flags V and UI are set (page 9-14). On the 8080 the codes CB, DD, ED and FD jump to and call the address after them, not address 0. The listing shows the right names and lengths. `CPU80C85B` takes the 8085's clock states.
- 8085: ANA r, ANA M and ANI always set the auxiliary carry AC, as Intel's MCS-80/85 Family User's Manual (January 1983, pages 5-9 and 5-10) says; they set it the 8080's way, from bit 3 of the operands. The flags as letters (`GetFlagsAsString`, `SetFlagsFromString`, the register `Flags` of the debugger) show and take V and UI on the 8085, as `SzuAPvc`; they left the two out. The 8080 is unchanged in both.
- An interrupt on INTR can be answered with a CALL and its address, as an 8259 does: `Set_INTR_Opcode(opcode, operand)`. A CALL ended in a null reference.
- After HLT the CPU stands still: `ExecuteOne` lets one clock pass and runs nothing until an interrupt is taken. It ran on with the next instruction.
- HLT ends only for RESET or an interrupt that is taken. One that was masked or switched off ended it too.
- Clock states checked against Intel's MCS-80/85 Family User's Manual, January 1983, table 5-1, one test for each opcode. Wrong on the 8085: JMP 7 (is 10), a taken conditional jump 7 (10), CALL 9 (18), a taken conditional call 15 (18), RIM and SIM 7 (4), XCHG 5 (4). Wrong on the 8080: XCHG 5 (4). RSTV on the 8085 took 0 or 6 (is 6 or 12), JNUI and JUI taken 7 (10).
- The clocks of an interrupt entry are counted. They were lost, so an interrupt took no time at all. `ExecuteOne` returns them together with the first instruction of the handler, `TotalCycles` has them, and the trace shows the handler starting after them. `CheckForInterrupt` returns them.

### Added
- The debugger steps over CALL and RST: the subroutine runs to its end.

- Package scaffolded from `src\eng\_template`.
- `Intel8080Registers : RegistersBase` — every architectural register with `[Register]` / `[RegisterGroup]` attributes, flag byte ↔ bool conversion, interrupt latch with RST7.5 sticky flip-flop and TRAP non-maskable rule.
- `Intel8080Instruction : InstructionBase` — 8080 and 8085 cycle-count tables, operand-kind detection from mnemonic suffix, flags populated from `[InstructionMetadata]` at table-build time.
- `Intel8080FetchedInstruction : FetchedInstructionBase` — 8080-specific `OpcodeArgument` field.
- `Intel8080Instructionset : IInstructionset` — full 256-opcode dispatch table. Every opcode registered including illegal/undocumented ones (DSUB, AHRL, RDEL, LDHI, LDSI, SHLX, LHLX, JNUI, JUI).
- Instruction handlers ported from `Emulated.HW\Intel\CPU\i8080` — 5 partial-class files preserving every comment verbatim:
  - `Intel8080Instructionset.DataTransfer.cs` — MOV, MVI, LXI, LDA, STA, LHLD, SHLD, LDAX, STAX, XCHG, PCHL, SPHL, …
  - `Intel8080Instructionset.ArithmeticAndLogical.cs` — ADD, ADC, SUB, SBB, INR, DCR, INX, DCX, DAD, ADI, ACI, SUI, SBI, ANA, XRA, ORA, CMP, ANI, XRI, ORI, CPI, RLC, RRC, RAL, RAR, DAA, CMA, CMC, STC.
  - `Intel8080Instructionset.Branch.cs` — JMP, Jcc, CALL, Ccc, RET, Rcc, RST.
  - `Intel8080Instructionset.Stack.cs` — PUSH, POP, XTHL.
  - `Intel8080Instructionset.IOAndControl.cs` — IN, OUT, EI, DI, HLT, NOP, RIM, SIM.
- `[DapInstruction(isCall, isReturn, isConditional)]` usages translated to the new `[InstructionMetadata(InstructionFlags.IsCallInstruction | ...)]` shape for call-stack tracker integration.
- `Cpu8080 : CpuBase` — strongly-typed `_regs`, `_inst` fields (no `CpuContext`, no generics, no runtime casts per PACKAGE-STANDARD.md §6.12). `BranchTaken` flag for conditional-call/return tracking.
- `Cpu8080.Fetch.cs` — fetch/decode pipeline reads opcode and trailing operands based on `OpcodeDataType`.
- `Cpu8080.Stack.cs` — little-endian push/pop helpers used by CALL, RET, PUSH, POP.
- `Cpu8080.ExecuteOne()` — non-virtual hot-path execute loop: fetch, decode, advance PC, invoke handler, account cycles + instructions on both the registers and `CpuBase` counters. Integrates the attachable tracer (`TraceActive` fast gate + `TraceInstruction(Before/After)` calls).
- `Cpu8080PerfTests` — §7.1 1M-instruction perf gate (NOP loop, >1M instr/sec floor) plus the full §7.2 8-scenario debugger/tracer overhead matrix.
- 36 NUnit tests total: 15 inheritance / flag / interrupt tests, 12 execution tests (NOP, MVI, MOV, LXI, ADD with Z/C flags, JMP, CALL/RET round-trip, PUSH/POP PSW, HLT), 9 perf tests.

### Verified

- Full build clean under `TreatWarningsAsErrors=true`.
- Reference numbers on 12th-gen i7-12700 (machine under load): ~120 ns/instruction for a plain NOP loop (8.3M instr/sec), ~94 ns/instruction with tracer attached but disabled (10.6M instr/sec) — confirms the fast gate is near-zero overhead.

### Not yet in this release

- CP/M BDOS memory-hook integration (`IMemoryHookProvider`).
- `Cpu8080Disassembler : DisassemblerBase`.
- Complete 8080-specific trace formatter (`Cpu8080DisassemblyTracer`).
- Interrupt-service pipeline (CheckForInterrupt + vectored restart).
- Full call-stack tracker integration (the `[InstructionMetadata]` tags are in place, the hook wiring follows when `ICallStackTracker` lands on `Machine.AttachDebugger`).
- Comprehensive per-instruction execution tests (each of the 244 documented opcodes would need its own single-step test).
