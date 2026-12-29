//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// MOS 6502 / WDC 65C02 instruction set — preserves the legacy
    /// <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs</c> pipeline shape so the port
    /// matches the architecture users already know:
    ///
    /// <list type="number">
    ///   <item><description><c>CalculateAbsoluteAddress(mode)</c> — advances PC past the operand bytes, populates <c>regs.AddressAbsolute</c> and <c>regs.AddressRelative</c>, bumps the cycle counter on page-crossing reads.</description></item>
    ///   <item><description><c>fetch()</c> — reads the byte at <c>regs.AddressAbsolute</c> into <c>regs.FetchedValue</c>, with the legacy "AbsoluteX / AbsoluteY double-read" quirk preserved (matters for VIC-II $D019 ACK behaviour on the C64).</description></item>
    ///   <item><description>instruction handler runs — consumes <c>regs.FetchedValue</c>, produces a result, optionally calls <c>store(value)</c>.</description></item>
    ///   <item><description><c>store(value)</c> — writes the result to memory at <c>regs.AddressAbsolute</c> or back to the accumulator based on addressing mode.</description></item>
    /// </list>
    ///
    /// <para>This class is split into partial files per category (Pipeline / Interrupts
    /// / LoadStore / Arithmetic / Logic / Branch / Stack / Control / Undocumented /
    /// CMOS) following PACKAGE-STANDARD.md §6.12 and §6.12b. The dispatch table lives
    /// in this file; handlers live in their per-category partial files.</para>
    /// </summary>
    public partial class MOS6502Instructionset : IInstructionset
    {
        // Strongly-typed fields (no CpuContext, no generics, no runtime casts — §6.12).
        private readonly CpuMOS6502 _cpu;
        private readonly MOS6502Registers _regs;
        // The bus for instruction bytes, and for reads the instruction has no use for.
        private readonly ISystemBus _bus;

        // The bus for data: the same, or while a debugger watches one in front of it that reports each access.
        private ISystemBus _data;
        private readonly CpuLevel6502 _cpuLevel;

        /// <summary>
        /// Flat 256-entry opcode dispatch table — one slot per byte opcode, populated
        /// once in the constructor. Hot-path lookup is a direct indexed array access
        /// (single <c>mov</c> + bounds-check elision on the JIT when the index is a
        /// <c>byte</c>) — no hash, no equality check, no enumerator allocation. Slots
        /// for undefined opcodes stay <c>null</c>; the fetch path treats null as an
        /// illegal-instruction trap and stops the CPU.
        /// </summary>
        public readonly MOS6502Instruction?[] OpcodeTable = new MOS6502Instruction?[256];

        private int _instructionCount;

        /// <summary>Number of registered (non-null) entries in <see cref="OpcodeTable"/> — used by diagnostics.</summary>
        public int InstructionCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _instructionCount;
        }

        /// <summary>
        /// Build the instruction set for <paramref name="cpu"/>. Every instruction
        /// handler takes references it needs via strongly-typed ctor parameters, so
        /// the dispatch table is fully populated by the time this constructor
        /// returns — no lazy init, no <c>CpuContext</c> object.
        /// </summary>
        /// <param name="cpu">CPU this instruction set is bound to.</param>
        /// <param name="regs">6502 register file.</param>
        /// <param name="bus">System bus the pipeline and handlers read/write memory through.</param>
        /// <param name="cpuLevel">Silicon variant (NMOS / CMOS_65C02) — gates variant-specific handlers.</param>
        public MOS6502Instructionset(CpuMOS6502 cpu, MOS6502Registers regs, ISystemBus bus, CpuLevel6502 cpuLevel)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _data = bus;
            _cpuLevel = cpuLevel;

            initializeInstructions();
        }

        /// <summary>
        /// Sets the bus the instructions read and write data on. See <see cref="CpuMOS6502.WatchLogicalAccesses"/>.
        /// </summary>
        /// <param name="bus">
        /// The machine's bus, or one in front of it.
        /// </param>
        internal void SetDataBus(ISystemBus bus) => _data = bus;

        /// <summary>
        /// Look up the handler for <paramref name="opcode"/>. Returns null for opcodes
        /// outside the implemented range — the fetch path treats that as an
        /// illegal-instruction trap. Direct indexed access into
        /// <see cref="OpcodeTable"/>, one <c>mov</c> on the JIT output.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public InstructionBase? LookupInstruction(byte opcode)
        {
            return OpcodeTable[opcode];
        }

        /// <summary>Fast-path lookup returning the typed instruction directly (skips the <see cref="InstructionBase"/> upcast used by <see cref="IInstructionset.LookupInstruction"/>).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MOS6502Instruction? Lookup(byte opcode)
        {
            return OpcodeTable[opcode];
        }

        /// <summary>Dump every registered opcode as a human-readable string — used by the disassembler's "list all" command and by tests.</summary>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> list = new List<string>();

            int totopcodes = 0;
            for (int i = 0; i < OpcodeTable.Length; i++)
            {
                MOS6502Instruction? instr = OpcodeTable[i];
                if (instr == null) continue;

                string decoded = $"OpCode: {instr.OpCode:X2} {instr.OpCodeName.PadRight(5, ' ')}  AddressingMode:{instr.AddressingMode.ToString().PadRight(18, ' ')}  CyclesNMOS:{instr.Cycles}  CyclesCMOS:{instr.CyclesCMOS}";
                if (instr.Illegal) decoded += " ILLEGAL";
                list.Add(decoded);
                totopcodes++;
            }

            list.Add($"Total number of implemented opcodes {totopcodes}");
            return list;
        }

        /// <summary>
        /// Register one opcode. Throws if the opcode slot is already occupied — catches
        /// table-build bugs at construction time rather than letting one registration
        /// silently clobber another.
        /// </summary>
        private void AddToDictionary(MOS6502Instruction instr)
        {
            byte idx = (byte)instr.OpCode;
            if (OpcodeTable[idx] != null)
            {
                throw new InvalidOperationException($"Opcode 0x{idx:X2} already registered as '{OpcodeTable[idx]!.OpCodeName}'; cannot re-register as '{instr.OpCodeName}'.");
            }

            // When building a CMOS 65C02 table, undocumented NMOS opcodes are silently
            // replaced with NOPs of equivalent size — matches silicon. Callers that
            // register a CMOS-specific opcode with a higher MinimumCpuLevel simply go
            // through untouched because we only skip / remap inside the table builder.
            OpcodeTable[idx] = instr;
            _instructionCount++;
        }

        /// <summary>
        /// Populate the 256-entry dispatch table. Ported from legacy
        /// <c>Emulated.HW\MOS\CPU\MOS6502\Instructions.cs initializeInstructions</c>.
        /// Every slot is registered exactly once (including the 81 NMOS illegals).
        /// The 65C02 path transforms the illegal slots into NOPs via
        /// <see cref="RemapIllegalsForCMOS"/> after the initial registration, so a
        /// single source of truth drives both variants.
        /// </summary>
        internal void initializeInstructions()
        {
            // ## OpCodes 00-0F
            AddToDictionary(new MOS6502Instruction(0x00, "BRK", AddressingMode.Implicit, BRK, 7, 7));
            AddToDictionary(new MOS6502Instruction(0x01, "ORA", AddressingMode.IndirectX, ORA, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x02, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x03, "SLO", AddressingMode.IndirectX, SLO, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x04, "NOP", AddressingMode.ZeroPage, NOP, 3, 3, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x05, "ORA", AddressingMode.ZeroPage, ORA, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x06, "ASL", AddressingMode.ZeroPage, ASL, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x07, "SLO", AddressingMode.ZeroPage, SLO, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x08, "PHP", AddressingMode.Implicit, PHP, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x09, "ORA", AddressingMode.Immediate, ORA, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x0A, "ASL", AddressingMode.Accumulator, ASL, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x0B, "ANC", AddressingMode.Immediate, ANC, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x0C, "NOP", AddressingMode.Absolute, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x0D, "ORA", AddressingMode.Absolute, ORA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x0E, "ASL", AddressingMode.Absolute, ASL, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x0F, "SLO", AddressingMode.Absolute, SLO, 6, 6, illegal: true));

            // ## OpCodes 10-1F
            AddToDictionary(new MOS6502Instruction(0x10, "BPL", AddressingMode.Relative, BPL, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x11, "ORA", AddressingMode.IndirectY, ORA, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x12, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x13, "SLO", AddressingMode.IndirectY, SLO, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x14, "NOP", AddressingMode.ZeroPageX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x15, "ORA", AddressingMode.ZeroPageX, ORA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x16, "ASL", AddressingMode.ZeroPageX, ASL, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x17, "SLO", AddressingMode.ZeroPageX, SLO, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x18, "CLC", AddressingMode.Implicit, CLC, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x19, "ORA", AddressingMode.AbsoluteY, ORA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x1A, "NOP", AddressingMode.Implicit, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x1B, "SLO", AddressingMode.AbsoluteY, SLO, 7, 7, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x1C, "NOP", AddressingMode.AbsoluteX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x1D, "ORA", AddressingMode.AbsoluteX, ORA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x1E, "ASL", AddressingMode.AbsoluteX, ASL, 7, 6));
            AddToDictionary(new MOS6502Instruction(0x1F, "SLO", AddressingMode.AbsoluteX, SLO, 7, 7, illegal: true));

            // ## OpCodes 20-2F
            AddToDictionary(new MOS6502Instruction(0x20, "JSR", AddressingMode.Absolute, JSR, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x21, "AND", AddressingMode.IndirectX, AND, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x22, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x23, "RLA", AddressingMode.IndirectX, RLA, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x24, "BIT", AddressingMode.ZeroPage, BIT, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x25, "AND", AddressingMode.ZeroPage, AND, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x26, "ROL", AddressingMode.ZeroPage, ROL, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x27, "RLA", AddressingMode.ZeroPage, RLA, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x28, "PLP", AddressingMode.Implicit, PLP, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x29, "AND", AddressingMode.Immediate, AND, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x2A, "ROL", AddressingMode.Accumulator, ROL, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x2B, "ANC", AddressingMode.Immediate, ANC, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x2C, "BIT", AddressingMode.Absolute, BIT, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x2D, "AND", AddressingMode.Absolute, AND, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x2E, "ROL", AddressingMode.Absolute, ROL, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x2F, "RLA", AddressingMode.Absolute, RLA, 6, 6, illegal: true));

            // ## OpCodes 30-3F
            AddToDictionary(new MOS6502Instruction(0x30, "BMI", AddressingMode.Relative, BMI, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x31, "AND", AddressingMode.IndirectY, AND, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x32, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x33, "RLA", AddressingMode.IndirectY, RLA, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x34, "NOP", AddressingMode.ZeroPageX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x35, "AND", AddressingMode.ZeroPageX, AND, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x36, "ROL", AddressingMode.ZeroPageX, ROL, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x37, "RLA", AddressingMode.ZeroPageX, RLA, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x38, "SEC", AddressingMode.Implicit, SEC, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x39, "AND", AddressingMode.AbsoluteY, AND, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x3A, "NOP", AddressingMode.Implicit, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x3B, "RLA", AddressingMode.AbsoluteY, RLA, 7, 7, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x3C, "NOP", AddressingMode.AbsoluteX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x3D, "AND", AddressingMode.AbsoluteX, AND, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x3E, "ROL", AddressingMode.AbsoluteX, ROL, 7, 6));
            AddToDictionary(new MOS6502Instruction(0x3F, "RLA", AddressingMode.AbsoluteX, RLA, 7, 7, illegal: true));

            // ## OpCodes 40-4F
            AddToDictionary(new MOS6502Instruction(0x40, "RTI", AddressingMode.Implicit, RTI, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x41, "EOR", AddressingMode.IndirectX, EOR, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x42, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x43, "SRE", AddressingMode.IndirectX, SRE, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x44, "NOP", AddressingMode.ZeroPage, NOP, 3, 3, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x45, "EOR", AddressingMode.ZeroPage, EOR, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x46, "LSR", AddressingMode.ZeroPage, LSR, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x47, "SRE", AddressingMode.ZeroPage, SRE, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x48, "PHA", AddressingMode.Implicit, PHA, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x49, "EOR", AddressingMode.Immediate, EOR, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x4A, "LSR", AddressingMode.Accumulator, LSR, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x4B, "ALR", AddressingMode.Immediate, ALR, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x4C, "JMP", AddressingMode.Absolute, JMP, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x4D, "EOR", AddressingMode.Absolute, EOR, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x4E, "LSR", AddressingMode.Absolute, LSR, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x4F, "SRE", AddressingMode.Absolute, SRE, 6, 6, illegal: true));

            // ## OpCodes 50-5F
            AddToDictionary(new MOS6502Instruction(0x50, "BVC", AddressingMode.Relative, BVC, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x51, "EOR", AddressingMode.IndirectY, EOR, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x52, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x53, "SRE", AddressingMode.IndirectY, SRE, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x54, "NOP", AddressingMode.ZeroPageX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x55, "EOR", AddressingMode.ZeroPageX, EOR, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x56, "LSR", AddressingMode.ZeroPageX, LSR, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x57, "SRE", AddressingMode.ZeroPageX, SRE, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x58, "CLI", AddressingMode.Implicit, CLI, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x59, "EOR", AddressingMode.AbsoluteY, EOR, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x5A, "NOP", AddressingMode.Implicit, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x5B, "SRE", AddressingMode.AbsoluteY, SRE, 7, 7, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x5C, "NOP", AddressingMode.AbsoluteX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x5D, "EOR", AddressingMode.AbsoluteX, EOR, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x5E, "LSR", AddressingMode.AbsoluteX, LSR, 7, 6));
            AddToDictionary(new MOS6502Instruction(0x5F, "SRE", AddressingMode.AbsoluteX, SRE, 7, 7, illegal: true));

            // ## OpCodes 60-6F
            AddToDictionary(new MOS6502Instruction(0x60, "RTS", AddressingMode.Implicit, RTS, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x61, "ADC", AddressingMode.IndirectX, ADC, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x62, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x63, "RRA", AddressingMode.IndirectX, RRA, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x64, "NOP", AddressingMode.ZeroPage, NOP, 3, 3, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x65, "ADC", AddressingMode.ZeroPage, ADC, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x66, "ROR", AddressingMode.ZeroPage, ROR, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x67, "RRA", AddressingMode.ZeroPage, RRA, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x68, "PLA", AddressingMode.Implicit, PLA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x69, "ADC", AddressingMode.Immediate, ADC, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x6A, "ROR", AddressingMode.Accumulator, ROR, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x6B, "ARR", AddressingMode.Immediate, ARR, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x6C, "JMP", AddressingMode.Indirect, JMP, 5, 6));   // 65C02 fixes page-boundary bug + 1 cycle
            AddToDictionary(new MOS6502Instruction(0x6D, "ADC", AddressingMode.Absolute, ADC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x6E, "ROR", AddressingMode.Absolute, ROR, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x6F, "RRA", AddressingMode.Absolute, RRA, 6, 6, illegal: true));

            // ## OpCodes 70-7F
            AddToDictionary(new MOS6502Instruction(0x70, "BVS", AddressingMode.Relative, BVS, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x71, "ADC", AddressingMode.IndirectY, ADC, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x72, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x73, "RRA", AddressingMode.IndirectY, RRA, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x74, "NOP", AddressingMode.ZeroPageX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x75, "ADC", AddressingMode.ZeroPageX, ADC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x76, "ROR", AddressingMode.ZeroPageX, ROR, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x77, "RRA", AddressingMode.ZeroPageX, RRA, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x78, "SEI", AddressingMode.Implicit, SEI, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x79, "ADC", AddressingMode.AbsoluteY, ADC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x7A, "NOP", AddressingMode.Implicit, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x7B, "RRA", AddressingMode.AbsoluteY, RRA, 7, 7, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x7C, "NOP", AddressingMode.AbsoluteX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x7D, "ADC", AddressingMode.AbsoluteX, ADC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x7E, "ROR", AddressingMode.AbsoluteX, ROR, 7, 6));
            AddToDictionary(new MOS6502Instruction(0x7F, "RRA", AddressingMode.AbsoluteX, RRA, 7, 7, illegal: true));

            // ## OpCodes 80-8F
            AddToDictionary(new MOS6502Instruction(0x80, "NOP", AddressingMode.Immediate, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x81, "STA", AddressingMode.IndirectX, STA, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x82, "NOP", AddressingMode.Immediate, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x83, "SAX", AddressingMode.IndirectX, SAX, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x84, "STY", AddressingMode.ZeroPage, STY, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x85, "STA", AddressingMode.ZeroPage, STA, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x86, "STX", AddressingMode.ZeroPage, STX, 3, 3));
            AddToDictionary(new MOS6502Instruction(0x87, "SAX", AddressingMode.ZeroPage, SAX, 3, 3, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x88, "DEY", AddressingMode.Implicit, DEY, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x89, "NOP", AddressingMode.Immediate, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x8A, "TXA", AddressingMode.Implicit, TXA, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x8B, "ANE", AddressingMode.Immediate, ANE, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x8C, "STY", AddressingMode.Absolute, STY, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x8D, "STA", AddressingMode.Absolute, STA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x8E, "STX", AddressingMode.Absolute, STX, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x8F, "SAX", AddressingMode.Absolute, SAX, 4, 4, illegal: true));

            // ## OpCodes 90-9F
            AddToDictionary(new MOS6502Instruction(0x90, "BCC", AddressingMode.Relative, BCC, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x91, "STA", AddressingMode.IndirectY, STA, 6, 6));
            AddToDictionary(new MOS6502Instruction(0x92, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x93, "SHA", AddressingMode.IndirectY, SHA, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x94, "STY", AddressingMode.ZeroPageX, STY, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x95, "STA", AddressingMode.ZeroPageX, STA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x96, "STX", AddressingMode.ZeroPageY, STX, 4, 4));
            AddToDictionary(new MOS6502Instruction(0x97, "SAX", AddressingMode.ZeroPageY, SAX, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x98, "TYA", AddressingMode.Implicit, TYA, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x99, "STA", AddressingMode.AbsoluteY, STA, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x9A, "TXS", AddressingMode.Implicit, TXS, 2, 2));
            AddToDictionary(new MOS6502Instruction(0x9B, "TAS", AddressingMode.AbsoluteY, TAS, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x9C, "SHY", AddressingMode.AbsoluteX, SHY, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x9D, "STA", AddressingMode.AbsoluteX, STA, 5, 5));
            AddToDictionary(new MOS6502Instruction(0x9E, "SHX", AddressingMode.AbsoluteY, SHX, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0x9F, "SHA", AddressingMode.AbsoluteY, SHA, 5, 5, illegal: true));

            // ## OpCodes A0-AF
            AddToDictionary(new MOS6502Instruction(0xA0, "LDY", AddressingMode.Immediate, LDY, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xA1, "LDA", AddressingMode.IndirectX, LDA, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xA2, "LDX", AddressingMode.Immediate, LDX, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xA3, "LAX", AddressingMode.IndirectX, LAX, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xA4, "LDY", AddressingMode.ZeroPage, LDY, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xA5, "LDA", AddressingMode.ZeroPage, LDA, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xA6, "LDX", AddressingMode.ZeroPage, LDX, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xA7, "LAX", AddressingMode.ZeroPage, LAX, 3, 3, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xA8, "TAY", AddressingMode.Implicit, TAY, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xA9, "LDA", AddressingMode.Immediate, LDA, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xAA, "TAX", AddressingMode.Implicit, TAX, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xAB, "LAX", AddressingMode.Immediate, LAX_unstable, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xAC, "LDY", AddressingMode.Absolute, LDY, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xAD, "LDA", AddressingMode.Absolute, LDA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xAE, "LDX", AddressingMode.Absolute, LDX, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xAF, "LAX", AddressingMode.Absolute, LAX, 4, 4, illegal: true));

            // ## OpCodes B0-BF
            AddToDictionary(new MOS6502Instruction(0xB0, "BCS", AddressingMode.Relative, BCS, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xB1, "LDA", AddressingMode.IndirectY, LDA, 5, 5));
            AddToDictionary(new MOS6502Instruction(0xB2, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xB3, "LAX", AddressingMode.IndirectY, LAX, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xB4, "LDY", AddressingMode.ZeroPageX, LDY, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xB5, "LDA", AddressingMode.ZeroPageX, LDA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xB6, "LDX", AddressingMode.ZeroPageY, LDX, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xB7, "LAX", AddressingMode.ZeroPageY, LAX, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xB8, "CLV", AddressingMode.Implicit, CLV, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xB9, "LDA", AddressingMode.AbsoluteY, LDA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xBA, "TSX", AddressingMode.Implicit, TSX, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xBB, "LAS", AddressingMode.AbsoluteY, LAS, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xBC, "LDY", AddressingMode.AbsoluteX, LDY, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xBD, "LDA", AddressingMode.AbsoluteX, LDA, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xBE, "LDX", AddressingMode.AbsoluteY, LDX, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xBF, "LAX", AddressingMode.AbsoluteY, LAX, 4, 4, illegal: true));

            // ## OpCodes C0-CF
            AddToDictionary(new MOS6502Instruction(0xC0, "CPY", AddressingMode.Immediate, CPY, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xC1, "CMP", AddressingMode.IndirectX, CMP, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xC2, "NOP", AddressingMode.Immediate, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xC3, "DCP", AddressingMode.IndirectX, DCP, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xC4, "CPY", AddressingMode.ZeroPage, CPY, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xC5, "CMP", AddressingMode.ZeroPage, CMP, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xC6, "DEC", AddressingMode.ZeroPage, DEC, 5, 5));
            AddToDictionary(new MOS6502Instruction(0xC7, "DCP", AddressingMode.ZeroPage, DCP, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xC8, "INY", AddressingMode.Implicit, INY, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xC9, "CMP", AddressingMode.Immediate, CMP, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xCA, "DEX", AddressingMode.Implicit, DEX, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xCB, "SBX", AddressingMode.Immediate, SBX, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xCC, "CPY", AddressingMode.Absolute, CPY, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xCD, "CMP", AddressingMode.Absolute, CMP, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xCE, "DEC", AddressingMode.Absolute, DEC, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xCF, "DCP", AddressingMode.Absolute, DCP, 6, 6, illegal: true));

            // ## OpCodes D0-DF
            AddToDictionary(new MOS6502Instruction(0xD0, "BNE", AddressingMode.Relative, BNE, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xD1, "CMP", AddressingMode.IndirectY, CMP, 5, 5));
            AddToDictionary(new MOS6502Instruction(0xD2, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xD3, "DCP", AddressingMode.IndirectY, DCP, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xD4, "NOP", AddressingMode.ZeroPageX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xD5, "CMP", AddressingMode.ZeroPageX, CMP, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xD6, "DEC", AddressingMode.ZeroPageX, DEC, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xD7, "DCP", AddressingMode.ZeroPageX, DCP, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xD8, "CLD", AddressingMode.Implicit, CLD, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xD9, "CMP", AddressingMode.AbsoluteY, CMP, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xDA, "NOP", AddressingMode.Implicit, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xDB, "DCP", AddressingMode.AbsoluteY, DCP, 7, 7, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xDC, "NOP", AddressingMode.AbsoluteX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xDD, "CMP", AddressingMode.AbsoluteX, CMP, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xDE, "DEC", AddressingMode.AbsoluteX, DEC, 7, 7));
            AddToDictionary(new MOS6502Instruction(0xDF, "DCP", AddressingMode.AbsoluteX, DCP, 7, 7, illegal: true));

            // ## OpCodes E0-EF
            AddToDictionary(new MOS6502Instruction(0xE0, "CPX", AddressingMode.Immediate, CPX, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xE1, "SBC", AddressingMode.IndirectX, SBC, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xE2, "NOP", AddressingMode.Immediate, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xE3, "ISC", AddressingMode.IndirectX, ISC, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xE4, "CPX", AddressingMode.ZeroPage, CPX, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xE5, "SBC", AddressingMode.ZeroPage, SBC, 3, 3));
            AddToDictionary(new MOS6502Instruction(0xE6, "INC", AddressingMode.ZeroPage, INC, 5, 5));
            AddToDictionary(new MOS6502Instruction(0xE7, "ISC", AddressingMode.ZeroPage, ISC, 5, 5, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xE8, "INX", AddressingMode.Implicit, INX, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xE9, "SBC", AddressingMode.Immediate, SBC, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xEA, "NOP", AddressingMode.Implicit, NOP, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xEB, "USBC", AddressingMode.Immediate, SBC, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xEC, "CPX", AddressingMode.Absolute, CPX, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xED, "SBC", AddressingMode.Absolute, SBC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xEE, "INC", AddressingMode.Absolute, INC, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xEF, "ISC", AddressingMode.Absolute, ISC, 6, 6, illegal: true));

            // ## OpCodes F0-FF
            AddToDictionary(new MOS6502Instruction(0xF0, "BEQ", AddressingMode.Relative, BEQ, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xF1, "SBC", AddressingMode.IndirectY, SBC, 5, 5));
            AddToDictionary(new MOS6502Instruction(0xF2, "JAM", AddressingMode.Implicit, JAM, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xF3, "ISC", AddressingMode.IndirectY, ISC, 8, 8, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xF4, "NOP", AddressingMode.ZeroPageX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xF5, "SBC", AddressingMode.ZeroPageX, SBC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xF6, "INC", AddressingMode.ZeroPageX, INC, 6, 6));
            AddToDictionary(new MOS6502Instruction(0xF7, "ISC", AddressingMode.ZeroPageX, ISC, 6, 6, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xF8, "SED", AddressingMode.Implicit, SED, 2, 2));
            AddToDictionary(new MOS6502Instruction(0xF9, "SBC", AddressingMode.AbsoluteY, SBC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xFA, "NOP", AddressingMode.Implicit, NOP, 2, 2, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xFB, "ISC", AddressingMode.AbsoluteY, ISC, 7, 7, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xFC, "NOP", AddressingMode.AbsoluteX, NOP, 4, 4, illegal: true));
            AddToDictionary(new MOS6502Instruction(0xFD, "SBC", AddressingMode.AbsoluteX, SBC, 4, 4));
            AddToDictionary(new MOS6502Instruction(0xFE, "INC", AddressingMode.AbsoluteX, INC, 7, 7));
            AddToDictionary(new MOS6502Instruction(0xFF, "ISC", AddressingMode.AbsoluteX, ISC, 7, 7, illegal: true));

            // On CMOS 65C02:
            //   1. Replace specific illegal slots with their real 65C02 opcodes
            //      (STZ, BRA, PHX/PHY/PLX/PLY, TRB/TSB, BBR0..7/BBS0..7, RMB0..7/
            //      SMB0..7, WAI, STP, the zero-page-indirect ALU variants, INA/DEA,
            //      JMP ($nnnn,X)).
            //   2. Any remaining illegal slots get remapped to NOP with their legacy
            //      addressing mode preserved (so PC advances past the original
            //      operand bytes) — matches silicon's "undefined opcodes are NOP".
            if (_cpuLevel == CpuLevel6502.CMOS_65C02)
            {
                RegisterCMOSOverrides();
                RemapIllegalsForCMOS();
            }
        }

        /// <summary>
        /// Rewrite every opcode entry flagged as <see cref="MOS6502Instruction.Illegal"/>
        /// so its handler becomes <see cref="NOP"/> — matches 65C02 silicon, which
        /// replaces every NMOS illegal with a defined NOP (the addressing mode is
        /// preserved so PC advances past the original operand bytes).
        /// </summary>
        private void RemapIllegalsForCMOS()
        {
            for (int i = 0; i < OpcodeTable.Length; i++)
            {
                MOS6502Instruction? instr = OpcodeTable[i];
                if (instr != null && instr.Illegal)
                {
                    instr.Execute = NOP;
                    instr.OpCodeName = "NOP";
                }
            }
        }

        /// <summary>
        /// Reset the instruction-pipeline scratch state. Called from
        /// <see cref="CpuMOS6502.Reset"/> so any in-flight addressing-mode resolution
        /// state from before the reset does not leak into the post-reset fetch.
        /// </summary>
        public void ResetPipeline()
        {
            _regs.AddressAbsolute = 0;
            _regs.AddressRelative = 0;
            _regs.FetchedValue = 0;
            _regs.StoredValue = 0;
        }
    }
}
