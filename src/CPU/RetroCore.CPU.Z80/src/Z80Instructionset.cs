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

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Z80 instruction-set container: seven flat 256-entry dispatch tables, one per Z80 prefix family.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The lookup of an opcode on the hot path is a single indexed array access (bounds check elided for <c>byte</c>
    /// indices).
    /// </para>
    /// The seven tables:
    ///  - <see cref="RootTable"/>: the main table of unprefixed opcodes. 8080-compatible for the common subset, plus
    ///    the Z80's own opcodes (DJNZ, JR, EX AF,AF', EXX).
    ///  - <see cref="CbTable"/>: CB-prefixed. Bit manipulation (BIT, RES, SET), shifts (SLA, SRA, SRL, SLL), rotates
    ///    (RLC, RRC, RL, RR).
    ///  - <see cref="DdTable"/>: DD-prefixed. IX-based addressing variants of the main table. Unused entries fall back
    ///    to <see cref="RootTable"/> (the prefix consumed 4 T-states).
    ///  - <see cref="EdTable"/>: ED-prefixed. Extended instructions (LDIR, CPIR, RLD, IN r,(C), OUT (C),r, block I/O).
    ///    Unused entries are 2-byte NOPs (8 T-states).
    ///  - <see cref="FdTable"/>: FD-prefixed. IY-based addressing variants of the main table. Unused entries fall back
    ///    to <see cref="RootTable"/>.
    ///  - <see cref="DdcbTable"/>: DDCB-prefixed. IX-based bit manipulation (<c>BIT 7,(IX+d)</c>, <c>RES 0,(IX+d)</c>,
    ///    <c>SET 3,(IX+d)</c>).
    ///  - <see cref="FdcbTable"/>: FDCB-prefixed. IY-based bit manipulation.
    /// <para>
    /// The constructor fills the tables. A root slot that is null at fetch time is an illegal instruction and an ED
    /// slot that is null a 2-byte NOP, per silicon behaviour.
    /// </para>
    /// </remarks>
    public partial class Z80Instructionset : IInstructionset
    {
        /// <summary>
        /// Main (unprefixed) dispatch table, 256 entries. Slot 0x00 is NOP, 0x76 is HALT, and so on.
        /// </summary>
        public readonly Z80Instruction?[] RootTable = new Z80Instruction?[256];

        /// <summary>
        /// CB-prefixed dispatch table. All 256 slots used — CB instructions cover every combination of BIT/RES/SET ×
        /// bit-position × register/memory.
        /// </summary>
        public readonly Z80Instruction?[] CbTable = new Z80Instruction?[256];

        /// <summary>
        /// DD-prefixed dispatch table. Sparse — only opcodes that touch HL get an IX variant; the rest are null and
        /// fall back to root.
        /// </summary>
        public readonly Z80Instruction?[] DdTable = new Z80Instruction?[256];

        /// <summary>
        /// ED-prefixed dispatch table. Sparse — only a handful of extended opcodes are valid; the rest are treated as
        /// 2-byte NOP (8 T-states) per Zilog's documented behaviour.
        /// </summary>
        public readonly Z80Instruction?[] EdTable = new Z80Instruction?[256];

        /// <summary>
        /// FD-prefixed dispatch table. Mirror of <see cref="DdTable"/> but using IY instead of IX.
        /// </summary>
        public readonly Z80Instruction?[] FdTable = new Z80Instruction?[256];

        /// <summary>
        /// DDCB-prefixed dispatch table, 256 entries, as densely used as <see cref="CbTable"/>. The displacement byte
        /// precedes the opcode in the instruction stream.
        /// </summary>
        public readonly Z80Instruction?[] DdcbTable = new Z80Instruction?[256];

        /// <summary>
        /// FDCB-prefixed dispatch table. Mirror of <see cref="DdcbTable"/> but using IY instead of IX.
        /// </summary>
        public readonly Z80Instruction?[] FdcbTable = new Z80Instruction?[256];

        private readonly CpuZ80 _cpu;
        private readonly Z80Registers _regs;

        // The bus the instructions read and write data on: the machine's, or while a debugger watches one in front of
        // it that reports each access. Bytes of the instruction itself come from the CPU's Bus.
        private ISystemBus _bus;

        private int _instructionCount;

        /// <summary>
        /// Constructs the instruction set for <paramref name="cpu"/> and fills the tables.
        /// </summary>
        /// <param name="cpu">
        /// The CPU that runs the instructions.
        /// </param>
        /// <param name="regs">
        /// The registers the instructions work on.
        /// </param>
        /// <param name="bus">
        /// The bus the instructions read and write data on.
        /// </param>
        public Z80Instructionset(CpuZ80 cpu, Z80Registers regs, ISystemBus bus)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));

            InitializeInstructions();
        }

        /// <summary>
        /// The bus for data. See <see cref="CpuZ80.WatchLogicalAccesses"/>.
        /// </summary>
        internal ISystemBus DataBus
        {
            get => _bus;
            set => _bus = value;
        }

        /// <summary>
        /// Total number of registered (non-null) entries across all seven tables. Used by diagnostics.
        /// </summary>
        public int InstructionCount => _instructionCount;

        /// <summary>
        /// Resolves an opcode of the main (unprefixed) table.
        /// </summary>
        /// <remarks>
        /// Called through <see cref="IInstructionset"/>; the Z80 fetch pipeline picks the right prefix table directly
        /// and does not route through here.
        /// </remarks>
        /// <param name="opcode">
        /// The opcode byte.
        /// </param>
        /// <returns>
        /// The instruction, or null when the slot is empty.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public InstructionBase? LookupInstruction(byte opcode)
        {
            return RootTable[opcode];
        }

        /// <summary>
        /// Fast-path lookup returning the typed <see cref="Z80Instruction"/> directly — no upcast through
        /// <see cref="InstructionBase"/>.
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte.
        /// </param>
        /// <returns>
        /// The instruction, or null when the slot is empty.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Z80Instruction? Lookup(byte opcode) => RootTable[opcode];

        /// <summary>
        /// Lists every registered opcode of all seven tables as readable text, for diagnostic tooling.
        /// </summary>
        /// <returns>
        /// One line per opcode, and a last line with their number.
        /// </returns>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> list = new List<string>();

            DumpTable(list, RootTable, "root");
            DumpTable(list, CbTable, "CB  ");
            DumpTable(list, DdTable, "DD  ");
            DumpTable(list, EdTable, "ED  ");
            DumpTable(list, FdTable, "FD  ");
            DumpTable(list, DdcbTable, "DDCB");
            DumpTable(list, FdcbTable, "FDCB");

            list.Add($"Total number of registered opcodes across all tables: {_instructionCount}");
            return list;
        }

        /// <summary>
        /// Fills the dispatch tables. Each instruction category is registered by its own file of this class, one method
        /// per category.
        /// </summary>
        internal void InitializeInstructions()
        {
            // Handlers are split across partial-class files by instruction
            // family.
            RegisterLoadAndSimpleControl();
            RegisterArithmeticLogicRotate();
            RegisterConditionalControl();
            RegisterPortIO();
            RegisterCBPrefix();
            RegisterDDFDPrefix();
            RegisterEDPrefix();
            RegisterDDCBFDCBPrefix();
            SetIdleAfterFetch();
        }

        // ── Per-prefix registration helpers (used by the partial-class handler files) ─────

        /// <summary>
        /// Register a main-table (no-prefix) instruction.
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="operand">
        /// The kind of operand bytes that follow the opcode.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddRoot(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(RootTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.None, operand, undocumented));
        }

        /// <summary>
        /// Register a CB-prefixed instruction (bit manipulation, shifts, rotates).
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddCB(byte opcode, string name, InstructionExecute handler, byte cycles, bool undocumented = false)
        {
            AddToTable(CbTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.CB, Z80OperandKind.None, undocumented));
        }

        /// <summary>
        /// Register a DD-prefixed instruction (IX-based addressing).
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="operand">
        /// The kind of operand bytes that follow the opcode.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddDD(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(DdTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.DD, operand, undocumented));
        }

        /// <summary>
        /// Register an ED-prefixed instruction (extended).
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="operand">
        /// The kind of operand bytes that follow the opcode.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddED(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(EdTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.ED, operand, undocumented));
        }

        /// <summary>
        /// Register an FD-prefixed instruction (IY-based addressing).
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="operand">
        /// The kind of operand bytes that follow the opcode.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddFD(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(FdTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.FD, operand, undocumented));
        }

        /// <summary>
        /// Register a DDCB-prefixed instruction (IX-based bit manipulation; displacement precedes opcode).
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddDDCB(byte opcode, string name, InstructionExecute handler, byte cycles, bool undocumented = false)
        {
            AddToTable(DdcbTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.DDCB, Z80OperandKind.None, undocumented));
        }

        /// <summary>
        /// Register an FDCB-prefixed instruction (IY-based bit manipulation).
        /// </summary>
        /// <param name="opcode">
        /// The opcode byte, which is the index in the table.
        /// </param>
        /// <param name="name">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="handler">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        internal void AddFDCB(byte opcode, string name, InstructionExecute handler, byte cycles, bool undocumented = false)
        {
            AddToTable(FdcbTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.FDCB, Z80OperandKind.None, undocumented));
        }

        private static void DumpTable(List<string> sink, Z80Instruction?[] table, string label)
        {
            for (int i = 0; i < table.Length; i++)
            {
                Z80Instruction? instr = table[i];
                if (instr == null) continue;
                sink.Add($"[{label}] {i:X2} {instr.OpCodeName.PadRight(10, ' ')} cycles={instr.Cycles}");
            }
        }

        /// <summary>
        /// Registers an instruction in one of the dispatch tables.
        /// </summary>
        /// <remarks>
        /// The files of the instruction categories call this while the CPU is constructed, usually through one of the
        /// helpers for a prefix, such as <c>AddRoot(...)</c>.
        /// </remarks>
        /// <param name="table">
        /// The table of the prefix.
        /// </param>
        /// <param name="instr">
        /// The instruction; its opcode is the slot.
        /// </param>
        private void AddToTable(Z80Instruction?[] table, Z80Instruction instr)
        {
            byte idx = (byte)instr.OpCode;
            if (table[idx] != null)
            {
                throw new InvalidOperationException(
                    $"Opcode 0x{idx:X2} already registered in table for prefix {instr.Prefix}.");
            }
            table[idx] = instr;
            _instructionCount++;
        }
    }
}
