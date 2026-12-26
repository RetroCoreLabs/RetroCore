//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Kind of operand bytes that follow an 8080 / 8085 opcode — decoded from the
    /// trailing suffix of the mnemonic string when the instruction table is built.
    /// </summary>
    public enum OpcodeDataType
    {
        /// <summary>No operand — 1-byte instruction.</summary>
        None,

        /// <summary>One byte of immediate data follows (e.g., <c>MVI A, 42h</c>).</summary>
        ByteData,

        /// <summary>Two bytes of immediate data follow (e.g., <c>LXI B, 1234h</c>).</summary>
        WordData,

        /// <summary>Two bytes forming a 16-bit address follow (e.g., <c>JMP 1234h</c>).</summary>
        WordAddress
    }

    /// <summary>
    /// Intel 8080 / 8085 instruction descriptor — one entry per decoded opcode. Extends
    /// the generic <see cref="InstructionBase"/> with the 8085 cycle table and operand
    /// kind so the dispatcher and disassembler can share a single source of truth.
    ///
    /// Reference: https://pastraiser.com/cpu/i8080/i8080_opcodes.html
    /// </summary>
    public class Intel8080Instruction : InstructionBase
    {

        //https://pastraiser.com/cpu/i8080/i8080_opcodes.html

        private static readonly byte[] s_clockTicks8080 ={
/*      0  1  2  3  4  5  6  7  8  9  A  B  C  D  E  F  */
/* 0 */ 4, 10,7, 5, 5, 5, 7, 4, 4, 10,7, 5, 5, 5, 7, 4,
/* 1 */ 4, 10,7, 5, 5, 5, 7, 4, 4, 10,7, 5, 5, 5, 7, 4,
/* 2 */ 4, 10,16,5, 5, 5, 7, 4, 4, 10,16,5, 5, 5, 7, 4,
/* 3 */ 4, 10,13,5, 10,10,10,4, 4, 10,13,5, 5, 5, 7, 4,
/* 4 */ 5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
/* 5 */ 5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
/* 6 */ 5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
/* 7 */ 7, 7, 7, 7, 7, 7, 7, 7, 5, 5, 5, 5, 5, 5, 7, 5,
/* 8 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* 9 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* A */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* B */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* C */ 5, 10,10,10,11,11,7, 11,5, 10,10,10,11,17,7, 11,
/* D */ 5, 10,10,10,11,11,7, 11,5, 10,10,10,11,17,7, 11,
/* E */ 5, 10,10,18,11,11,7, 11,5, 5, 10,5, 11,17,7, 11,
/* F */ 5, 10,10,4, 11,11,7, 11,5, 5, 10,4, 11,17,7, 11
        };


        private static readonly byte[] s_clockTicks8085 ={
/*      0  1  2  3  4  5  6  7  8  9  A  B  C  D  E  F  */
/* 0 */ 4, 10,7, 6, 4, 4, 7, 4, 10,10,7, 6, 4, 4, 7, 4,
/* 1 */ 7, 10,7, 6, 4, 4, 7, 4, 10,10,7, 6, 4, 4, 7, 4,
/* 2 */ 7, 10,16,6, 4, 4, 7, 4, 10,10,16,6, 4, 4, 7, 4,
/* 3 */ 7, 10,13,6, 10,10,10,4, 10,10,13,6, 4, 4, 7, 4,
/* 4 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* 5 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* 6 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* 7 */ 7, 7, 7, 7, 7, 7, 5, 7, 4, 4, 4, 4, 4, 4, 7, 4,
/* 8 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* 9 */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* A */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* B */ 4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
/* C */ 6, 10,7, 7, 9, 12,7, 12,6, 10,7, 6, 9, 9, 7, 12,
/* D */ 6, 10,7, 10,9, 12,7, 12,6, 10,7, 10,9, 7, 7, 12,
/* E */ 6, 10,7, 16,9, 12,7, 12,6, 6, 7, 5, 9, 10,7, 12,
/* F */ 6, 10,7, 4, 9, 12,7, 12,6, 6, 7, 4, 9, 7, 7, 12
        };
        //TODO: Validate CD,DD,ED, EF

        /// <summary>Kind of operand bytes that follow this opcode — populated from the mnemonic suffix at table-build time.</summary>
        public OpcodeDataType OpcodeData { get; internal set; }

        /// <summary>Cycle count for this instruction when executing on an 8085 (cycle timings differ from the 8080 for some opcodes).</summary>
        public byte Cycles8085 { get; internal set; }

        /// <summary>True when the opcode is officially illegal / undefined on the 8080 (kept in the table so the decoder can flag it).</summary>
        public bool Illegal { get; internal set; }

        /// <summary>
        /// Build an instruction descriptor from its opcode, mnemonic, and execute callback.
        /// The mnemonic's trailing two characters (<c>,b</c>, <c>,d</c>, <c>,a</c>) are
        /// stripped into <see cref="OpcodeData"/> so the disassembler knows how to format
        /// the operand bytes, and cycle counts are looked up from the per-CPU tables.
        /// The <see cref="InstructionMetadataAttribute"/> on the delegate's method is
        /// consumed once here — zero runtime cost per instruction dispatched.
        /// </summary>
        /// <param name="opcode">Opcode byte value (0..255).</param>
        /// <param name="opcodeName">Mnemonic. Ends with <c>,b</c>, <c>,d</c>, or <c>,a</c> when the opcode takes trailing operand bytes.</param>
        /// <param name="operationsLogic">Delegate the CPU calls when executing this opcode.</param>
        /// <param name="illegal">True if the opcode is undefined on the 8080 silicon.</param>
        public Intel8080Instruction(byte opcode, string opcodeName, InstructionExecute operationsLogic, bool illegal = false)
        {
            OpCode = opcode;

            OpcodeData = DetectOpcodeData(opcodeName);
            if (OpcodeData != OpcodeDataType.None)
            {
                opcodeName = opcodeName.Substring(0, opcodeName.Length - 1);
            }

            OpCodeName = opcodeName;
            Execute = operationsLogic;
            Cycles = s_clockTicks8080[opcode];
            Cycles8085 = s_clockTicks8085[opcode];
            Illegal = illegal;

            // Extract flags from [InstructionMetadata] attribute - only at init, zero runtime cost
            Flags = InstructionMetadataAttribute.GetFlags(operationsLogic);
        }

        private static OpcodeDataType DetectOpcodeData(string opcodeName)
        {
            // Detect special char in opcode name
            // ,b = byte data
            // ,d = 16b data
            // ,a = 16b address

            if ((opcodeName.EndsWith(",b", StringComparison.Ordinal)) || (opcodeName.EndsWith(" b", StringComparison.Ordinal))) // Disasm: #$nn
                return OpcodeDataType.ByteData;

            if ((opcodeName.EndsWith(",d", StringComparison.Ordinal)) || (opcodeName.EndsWith(" d", StringComparison.Ordinal))) // Disasm: #$nnnn
                return OpcodeDataType.WordData;

            if ((opcodeName.EndsWith(",a", StringComparison.Ordinal)) || (opcodeName.EndsWith(" a", StringComparison.Ordinal))) // Disasm: $nnnn
                return OpcodeDataType.WordAddress;

            return OpcodeDataType.None;
        }
    }
}
