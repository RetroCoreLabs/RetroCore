# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Changed

- Indexed addressing with A or B as the offset takes 1 extra clock, as in Motorola's table, and not 2.
- The arithmetic, logic, shift, compare, push and pull instructions are written new from Motorola's programming manual and data sheets.
  The register list of a PSH or PUL postbyte names Y for bit 5, and S for bit 6 on the user stack.

### Added

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU counts its clocks from a table (`Normal`) and
  has no JIT.
- The debugger steps over BSR, LBSR, JSR and the software interrupts: the subroutine runs to its end.

### Initial port from `Emulated.HW\Motorola\CPU\MC6809`

- Package scaffolded from `src\eng\_template` — matches the layout of every sibling CPU package.
- `CCFlags` enum — 6809 Condition Code register bit layout (C, V, Z, N, I, H, F, E). Bit positions match silicon so the CC register is this enum cast to a byte.
- `MC6809Prefix` / `MC6809AddressingMode` enums — covers the three dispatch tables and all post-byte indexed sub-modes.
- `CpuState6809` mutable struct — hot-path state: main regs A/B, index X/Y, stacks S/U, direct-page DP, PC, condition code, interrupt latches (NMI/IRQ/FIRQ), SYNC / CWAI wait flags, cycle counters + stopMode.
- `MC6809Registers : RegistersBase` — dual-surface wrapper with `[Register]` attributes on five groups (Core / Accumulators / Index / Control / Debug). Every property forwards to `State.X`. Composite `D` register reads / writes as `A:B`.
- `MC6809Instruction : InstructionBase` — prefix family, addressing mode, illegal-opcode flag, byte length.
- `MC6809FetchedInstruction : FetchedInstructionBase` — immediate / post-byte / indexed-offset / offset-width / indirect / register-selector fields.
- `CpuMC6809 : CpuBase` shell — strongly-typed `Registers` / `Instructionset` / `Disassembler` fields, no `CpuContext`, no generics. `Reset()` reads the 16-bit reset vector from `0xFFFE` big-endian.
- Three-table dispatch (root / 0x10 / 0x11) with the full 6809 instruction set (~215 opcodes).
- Complete fetch pipeline including 5-bit / 8-bit / 16-bit / indirect / accumulator / PC-relative indexed addressing, `,R+`, `,R++`, `,-R`, `,--R` pre/post increment/decrement, and extended indirect (`[,address]`).
- Interrupt service pipeline for RESET, NMI, IRQ (honours `CCFlags.I`), FIRQ (honours `CCFlags.F`, saves PC+CC only), SWI, SWI2, SWI3. Supports SYNC and CWAI wait states; RTI distinguishes entire-vs-FIRQ frames via the `E` flag.
- Handler files:
  - `MC6809Instructionset.Accumulator8.cs` — ADCA/B, ADDA/B, ANDA/B, ASL/ASR/LSR/ROL/ROR (A/B/memory), BITA/B, CLR/CLRA/CLRB, CMPA/B, COM/COMA/COMB, DAA, DEC/DECA/DECB, EORA/B, INC/INCA/INCB, LDA/LDB, LSLA/LSLB, MUL, NEG/NEGA/NEGB, ORA/ORB, SBCA/B, STA/STB, SUBA/B, TST/TSTA/TSTB.
  - `MC6809Instructionset.Accumulator16.cs` — ADDD, CMPD, LDD, SEX, STD, SUBD.
  - `MC6809Instructionset.Branch.cs` — all simple + signed + unsigned branches (short and long variants), BSR, LBSR, BRA, BRN.
  - `MC6809Instructionset.Index.cs` — CMP X/Y/U/S, LEAX/LEAY/LEAU/LEAS, LD X/Y/U/S, ST X/Y/U/S, PSHS/PSHU/PULS/PULU, ABX.
  - `MC6809Instructionset.InterRegister.cs` — TFR, EXG (full post-byte decode with byte/word register mapping).
  - `MC6809Instructionset.Misc.cs` — NOP, SYNC, CWAI, SWI/SWI2/SWI3, JMP, JSR, RTS, RTI, ORCC, ANDCC, HCF (undocumented), 6309 stubs (OIM/AIM/EIM/TIM).
  - `MC6809Instructionset.Helpers.cs` — stack push/pull, flag helpers, sign-extension, effective-address computation for all addressing modes.
- Disassembler — `CpuMC6809Disassembler : DisassemblerBase` walking a memory range and formatting every addressing mode by delegating to the CPU's own fetch pipeline.
- **87 NUnit tests** covering: inheritance (`CpuBase` contract, dual-surface reflection, register layout), accumulator 8-bit + 16-bit ops, flag semantics for add / sub / cmp / inc / dec / neg / shifts / rotates, LDD / STD big-endian, TFR / EXG, ABX, LEA + indexed 5-bit addressing, NOP / BRA / BEQ / BNE / BCC / BCS / BMI / BPL / LBRA / LBEQ, JSR / RTS / BSR, PSH / PUL, SYNC wake-up, NMI / FIRQ / IRQ / SWI / SWI2 / SWI3 vector + frame semantics, RTI entire-vs-FIRQ frame restore, disassembler smoke.
- Performance gate — 1M NOP loop and 1M mixed-instruction loop; measured **31 MIPS (NOP)** and **17 MIPS (mixed)** in Release on dev hardware; required floor > 1 MIPS.

### Not yet in this release

- Deep indexed-mode disassembler formatting (currently emits `[post=$XX]` for indexed operands).
- `Machines.Dragon32` / Tandy CoCo machine host — the CPU is ready but a companion machine package is needed to validate full ROM boot end-to-end.
- Hitachi 6309 extensions (6309 opcodes are registered as illegal for disassembly but have no-op bodies).
