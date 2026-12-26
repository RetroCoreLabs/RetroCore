//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Motorola 6809 instruction descriptor — one entry per decoded opcode.
    /// Extends the generic <see cref="InstructionBase"/> with 6809-specific
    /// metadata: prefix family, addressing mode, instruction length, and the
    /// illegal-opcode flag.
    /// </summary>
    /// <remarks>
    /// <para>The 6809's instruction space is split across three 256-entry
    /// dispatch tables — root (no prefix), 0x10-prefix (long branches, <c>LDY</c>
    /// / <c>STY</c>, <c>CMPY</c>, <c>CMPD</c>, <c>LDS</c> / <c>STS</c>,
    /// <c>SWI2</c>), and 0x11-prefix (<c>CMPU</c>, <c>CMPS</c>, <c>SWI3</c>).
    /// Table construction fills in cycle counts + addressing modes per the
    /// Motorola MC6809 Programming Manual.</para>
    /// </remarks>
    public class MC6809Instruction : InstructionBase
    {
        /// <summary>
        /// Length of the opcode in bytes (including any prefix byte). Useful
        /// for disassemblers that need to step over an instruction without
        /// walking through the fetch pipeline.
        /// </summary>
        public byte Length;

        /// <summary>Addressing mode the instruction uses. Drives operand fetch and disassembly formatting.</summary>
        public MC6809AddressingMode AddressingMode;

        /// <summary>Prefix family this instruction belongs to — <see cref="MC6809Prefix.None"/> for the root table, <see cref="MC6809Prefix.P10"/> / <see cref="MC6809Prefix.P11"/> for the prefixed tables.</summary>
        public MC6809Prefix Prefix;

        /// <summary>True for opcodes not in the published instruction set (illegal / undefined slots). Executing one raises an illegal-opcode exception.</summary>
        public bool IllegalOpcode;

        /// <summary>
        /// Construct a 6809 instruction descriptor. Cycle count and addressing
        /// mode are caller-provided from the Motorola datasheet.
        /// </summary>
        /// <param name="opcode">The raw opcode byte (not including prefix).</param>
        /// <param name="opcodeName">Disassembly mnemonic (e.g., <c>"LDA"</c>, <c>"JSR"</c>).</param>
        /// <param name="operationsLogic">Handler delegate bound to a method on the CPU's instructionset.</param>
        /// <param name="mode">Addressing mode selector.</param>
        /// <param name="cycles">Base cycle count from the datasheet.</param>
        /// <param name="length">Total instruction length in bytes including prefix.</param>
        /// <param name="prefix">Which opcode table this instruction belongs to.</param>
        /// <param name="illegal">True for undocumented / illegal opcodes.</param>
        public MC6809Instruction(
            byte opcode,
            string opcodeName,
            InstructionExecute operationsLogic,
            MC6809AddressingMode mode,
            byte cycles,
            byte length,
            MC6809Prefix prefix = MC6809Prefix.None,
            bool illegal = false)
        {
            OpCode = opcode;
            OpCodeName = opcodeName;
            Execute = operationsLogic;
            AddressingMode = mode;
            Cycles = cycles;
            Length = length;
            Prefix = prefix;
            IllegalOpcode = illegal;
        }
    }
}
