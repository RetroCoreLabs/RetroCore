# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/).

## [0.1.0] - Unreleased

### Added

- The constructor takes `CpuOptions` as its last parameter, as every CPU does. The CPU has the timings `Normal` and
  `Accurate`; `RunsAs.Timing` is `Accurate` as soon as a bus clock or an access clock is attached.
- `CpuMOS6502.AttachAccessClock`: the CPU reports its clocks before each access to data and at the end of each
  instruction (`ICpuAccessClock`), so a machine reads a chip register in its own clock. For the 6502 and the 65C02.

### Fixed

- With an access clock attached the IRQ line is a level too: while a device holds it, the interrupt comes again after
  each RTI.
- The undocumented read-modify-write opcodes (SLO, RLA, SRE, RRA, DCP, ISC) write the value they read
  back before the new one, as ASL and INC do (2026-12-26).
- Two devices holding the IRQ line at once: with a bus clock attached the line is looked at in each
  clock, so an interrupt is no longer lost when one device lets go while the other still holds it
  (2026-12-26).
- Reported cycle counts now match the chip for every opcode (2026-11-01). LDA / LDX / LDY,
  AND / ORA / EOR, CMP, ADC and SBC each added one cycle on top of a table that already held the
  full count, so every one of them ran one cycle long (LDA #imm took 3); the undocumented
  instructions built on them (RRA, DCP, ISC and the undocumented SBC $EB) inherited it. Also: the NMOS 6502
  charged a cycle for decimal-mode ADC (only the 65C02 spends one; SBC now charges it on the
  65C02 too), ORA abs,Y was tabled at 2 cycles instead of 4, and the abs,X NOPs added a cycle
  every time instead of on a page cross. On the 65C02: ASL / ROL / LSR / ROR abs,X are 6 cycles,
  7 on a page cross; BIT abs,X is 4 plus the page cross; BRA is 3, 4 on a page cross; the abs,X
  NOPs $5C / $DC / $FC are always 4. Found because the Apple II disk boot ROM missed bytes when
  its read loop ran 30 cycles instead of 27. The single-step runner now also checks the count the
  CPU returns against the reference's cycle list (it compared only the bus accesses before), and
  all 512 SingleStepTests/65x02 opcode files pass with it (the JAM opcodes, which never finish,
  are left out of the count check only). `LDA_Immediate_LoadsAccumulator_UpdatesFlags` expected
  the old 3 cycles and now expects 2.

### Added
- The debugger steps over JSR and BRK: the subroutine runs to its end.

- Bus clock (`CpuMOS6502.BusClock.cs`, 2026-12-26): a machine can attach a callback that runs before
  every bus access, so its chips move on clock by clock inside an instruction. RDY then stops the CPU
  in read clocks only, and IRQ and NMI are looked at in the last clock but one, with the special cases
  of CLI, SEI and taken branches. NMOS only. Machines that do not attach one run as before.
- `CpuMOS6502.AneConstant`: the constant in the undocumented ANE, which differs from chip to chip.
- Package scaffolded from `src\eng\_template`. Project references wired to `RetroCore.Abstractions`, `RetroCore.Common`, `RetroCore.CPU.Base`, and `RetroCore.Debugger.Abstractions`.
- `CpuLevel6502` enum — `NMOS` + `CMOS_65C02` (WDC 65C816 reserved for a later revision).
- `CpuState6502` — mutable struct with public fields for A / X / Y (byte), SP (byte), PC (ushort), individual N / V / B / D / I / Z / C flags (Musashi-style), `CpuLevel` and `stopMode`. No heap references.
- `MOS6502Registers : RegistersBase` — dual-surface pattern (§6.12a of PACKAGE-STANDARD): `State` as a **field** (not property — avoids copy-on-mutation bug) plus `[Register]`-decorated property wrappers. Five `[RegisterGroup]` entries (Core, Main, Control, Flags, Debug).
- `MOS6502Instruction : InstructionBase` — per-variant cycle counts (`Cycles` NMOS + `CyclesCMOS`), `AddressingMode` field, `Illegal` flag, `MinimumCpuLevel` gate. `InstructionFlags` populated from `[InstructionMetadata]` at table-build time (zero runtime reflection).
- `MOS6502FetchedInstruction : FetchedInstructionBase` — `OpcodeArgument` + `PageCrossed`.
- `AddressingMode` enum — 15 modes (NMOS 13 + CMOS 65C02's `ZeroPageIndirect` and `AbsoluteIndirectX`).
- `CpuMOS6502 : CpuBase` — typed `_regs` / `_inst` / `_disasm` fields, non-virtual `ExecuteOne()`, `[CpuDescription]`, `BranchTaken` flag for conditional-branch tracking. Reset chains `base.Reset()` + `_regs.ResetRegs()` + pipeline scratch reset.
- `MOS6502Instructionset : IInstructionset` — flat 256-entry dispatch table populated once in ctor. CMOS variant remaps all 81 NMOS illegal slots to NOP via `RemapIllegalsForCMOS`.
- Legacy 6502 pipeline preserved verbatim in `MOS6502Instructionset.Pipeline.cs` — `CalculateAbsoluteAddress(mode)` / `fetch()` / `store(byte)` / `Push` / `Pop` / `Push16` / `Pop16`, including the NMOS JMP-indirect page-boundary hardware bug and the AbsoluteX / AbsoluteY double-read used by C64 VIC-II IO ACK behaviour.
- Interrupt service in `MOS6502Instructionset.Interrupts.cs` — `ServiceIRQ`, `ServiceNMI`, `ServiceReset`, `ServiceBRK`, `ServiceRTI`, `CheckAndServiceInterrupt` with RESET > NMI > IRQ priority and I-flag-gated IRQ masking. BRK-pushed status byte carries B=1; IRQ/NMI-pushed byte carries B=0.
- Instruction handlers ported byte-for-byte from legacy `Emulated.HW\MOS\CPU\MOS6502\Instructions.cs`, split per category:
  - `MOS6502Instructionset.LoadStore.cs` — LDA / LDX / LDY / STA / STX / STY.
  - `MOS6502Instructionset.Arithmetic.cs` — ADC / SBC (incl. decimal mode) / CMP / CPX / CPY / INC / DEC / INX / DEX / INY / DEY.
  - `MOS6502Instructionset.Logic.cs` — AND / ORA / EOR / BIT / ASL / LSR / ROL / ROR (all with the legacy pre-write-back IO-compat bugfix).
  - `MOS6502Instructionset.Branch.cs` — BCC / BCS / BEQ / BNE / BMI / BPL / BVC / BVS + shared `Branch(cond)` helper with +1/+2 cycle penalties, JMP / JSR / RTS / BRK / RTI / BRA (65C02).
  - `MOS6502Instructionset.Stack.cs` — PHA / PLA / PHP / PLP plus 65C02 PHX / PHY / PLX / PLY.
  - `MOS6502Instructionset.Control.cs` — NOP (with the 4-cycle multi-byte NOP cycle-penalty logic) / SEC / CLC / SEI / CLI / SED / CLD / CLV / TAX / TAY / TSX / TXA / TYA / TXS / JAM.
  - `MOS6502Instructionset.Undocumented.cs` — all 81 NMOS illegals (SLO, RLA, SRE, RRA, SAX, LAX, LAX unstable / LXA, DCP, ISC, ANC, ALR, ARR, ANE, LAS, SHA, SHX, SHY, TAS, SBX, JAM, plus the multi-byte NOPs). Stable and unstable variants included per the user's requirement ("everything in the original retrocore 6502"). On 65C02 these slots are silently replaced with NOPs of the same size by the dispatch-table builder.
- `CpuMOS6502Disassembler : DisassemblerBase` — all 15 addressing modes formatted using the canonical 6502 ASM conventions (`#$nn`, `$nn`, `$nn,X`, `$nnnn,Y`, `($nn,X)`, `($nn),Y`, `($nnnn)`, etc.).
- `CpuMOS6502.ExecuteOne()` — full pipeline: interrupt-boundary check → opcode fetch → dispatch lookup → address-mode resolution → operand fetch → trace hook (before) → handler invoke → trace hook (after) → cycle accounting.
- 68 NUnit tests across 5 fixtures:
  - `Cpu6502InheritanceTests` (15) — CpuBase contract, dual-surface read/write, CpuLevel handling, FLAGS round-trip, Reset semantics, RegisterLayout ordering.
  - `Cpu6502PipelineTests` (14) — addressing-mode resolution for every mode, page-crossing penalties, NMOS JMP-indirect bug, Push / Pop / Push16 / Pop16 round-trip.
  - `Cpu6502InterruptTests` (10) — NMI / IRQ / BRK / RTI / RESET flows, I-masking, B bit in pushed status byte, RESET > NMI > IRQ priority.
  - `Cpu6502ExecutionTests` (16) — end-to-end programs: LDA / STA / ADC / SBC / AND / INX / BEQ (taken / not-taken) / JSR + RTS round-trip / PHA + PLA / full register-transfer chain.
  - `Cpu6502DisassemblerTests` (13) — every addressing mode formatted correctly, range-disassembly walk.
- `InternalsVisibleTo` attribute on the package so tests can exercise internal pipeline helpers without promoting them to public API.

### Not yet in this release

- CMOS 65C02-specific opcodes (STZ / BRA / PHX / PHY / PLX / PLY / TRB / TSB / BBR / BBS / RMB / SMB / WAI / STP, ZeroPageIndirect variants of OR / AND / EOR / ADC / STA / LDA / CMP / SBC, AbsoluteIndirectX JMP). Addressing modes are ported; handlers + dispatch table entries land in a follow-up.
- SingleStepTests/65x02 JSON vector runner (per-opcode cycle-accurate vectors).
- Klaus Dormann functional-test regression (`6502_functional_test.bin`, `65C02_extended_opcodes_test.bin`).
- §7.1 1M-instruction perf gate + §7.2 8-scenario debugger / tracer overhead matrix.
- `[InstructionMetadata]` attribute decoration of handlers for `InstructionFlags.IsCallInstruction` / `IsReturnInstruction` (needed for call-stack tracker integration).
- Apple II complete-stack validator (`RetroCore.Machines.AppleII`) — new package with AppleIIKeyboard / AppleIISoftSwitches / AppleIIVideo / AppleIISpeaker chip ports.
