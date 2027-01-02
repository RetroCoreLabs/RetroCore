//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Zilog Z80 instruction descriptor, one entry per decoded opcode. Extends the generic
    /// <see cref="InstructionBase"/> with the prefix family, the operand kind and the undocumented-opcode flag.
    /// </summary>
    /// <remarks>
    /// The Z80's full instruction space is about 700 opcodes in five dispatch tables (main, CB, DD, ED, FD) and the two
    /// tables of the two-byte prefixes DDCB and FDCB for bit manipulation. Each table is a flat 256-entry array of
    /// <see cref="Z80Instruction"/> references, indexed by the opcode byte. Cycle counts and operand kinds follow the
    /// Z80 opcode table of pastraiser.com.
    /// </remarks>
    public class Z80Instruction : InstructionBase
    {
        /// <summary>
        /// Constructs a Z80 instruction descriptor.
        /// </summary>
        /// <remarks>
        /// The cycle count and the operand kind come from the caller, which takes both from the cycle table of the
        /// prefix (pastraiser.com).
        /// </remarks>
        /// <param name="opcode">
        /// The opcode byte after any prefix.
        /// </param>
        /// <param name="opcodeName">
        /// The assembler text, with placeholders for the operands.
        /// </param>
        /// <param name="operationsLogic">
        /// Runs the instruction.
        /// </param>
        /// <param name="cycles">
        /// Length in T-states; for a conditional branch the length when it is not taken.
        /// </param>
        /// <param name="prefix">
        /// The prefix family the opcode belongs to.
        /// </param>
        /// <param name="operandKind">
        /// The kind of operand bytes that follow the opcode.
        /// </param>
        /// <param name="undocumented">
        /// True when Zilog's manual leaves the opcode out.
        /// </param>
        public Z80Instruction(
            uint opcode,
            string opcodeName,
            InstructionExecute operationsLogic,
            byte cycles,
            Z80Prefix prefix = Z80Prefix.None,
            Z80OperandKind operandKind = Z80OperandKind.None,
            bool undocumented = false)
        {
            OpCode = opcode;
            OpCodeName = opcodeName;
            Execute = operationsLogic;
            Cycles = cycles;
            Prefix = prefix;
            OperandKind = operandKind;
            Undocumented = undocumented;
        }

        /// <summary>
        /// Prefix family this instruction belongs to — None for the main table, CB/DD/ED/FD for the prefixed tables.
        /// </summary>
        public Z80Prefix Prefix { get; internal set; }

        /// <summary>
        /// Operand bytes that follow the opcode — decoded by the fetch pipeline and stashed in
        /// <see cref="Z80FetchedInstruction.OperandData"/>.
        /// </summary>
        public Z80OperandKind OperandKind { get; internal set; }

        /// <summary>
        /// True when the opcode is an undocumented instruction (e.g., the "SLL" shift, IX-high / IX-low sub-register
        /// access via DD-prefixed main-table opcodes).
        /// </summary>
        public bool Undocumented { get; internal set; }

        /// <summary>
        /// Gets the T-states that follow the fetch of the opcode before anything else is done, with I and R on the
        /// address bus: INC ss has two, ADD HL,ss seven, PUSH one. They are part of <see cref="InstructionBase.Cycles"/>,
        /// and are run as cycles of their own when the machine has given the CPU an <see cref="IZ80BusClock"/>.
        /// </summary>
        public byte IdleAfterFetch { get; internal set; }
    }
}
