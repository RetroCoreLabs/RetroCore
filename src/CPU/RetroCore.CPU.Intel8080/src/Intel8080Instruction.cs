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
    /// </summary>
    public class Intel8080Instruction : InstructionBase
    {
        // TO BE WRITTEN from Intel's manuals: the clock states of each opcode on the 8080 and on the
        // 8085. A conditional instruction has the count for "not taken" here; its handler adds the
        // rest when it is taken.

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
            Cycles = throw new NotImplementedException();
            Cycles8085 = throw new NotImplementedException();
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
