//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// XOR - Exclusive OR
        /// 
        /// Format: tn XOR &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BIn XOR (bit 'xor' register)  Hex 0xFDFC + (n-1)
        ///   BYn XOR (byte 'xor' register) Hex 0xFCA0 + (n-1)
        ///   Hn XOR  (halfword 'xor' register) Hex 0xFCA4 + (n-1)
        ///   Wn XOR  (word 'xor' register) Hex 0x00A4 + (n-1)
        /// 
        /// Operation: Rn XOR &lt;operand&gt; -&gt; Rn
        /// 
        /// Description:
        ///   A bitwise exclusive OR is performed between the contents of the 
        ///   specified register and the &lt;operand&gt; and the result is stored in 
        ///   the register. When the data type is BI, BY, or H, the upper part 
        ///   of the register is zero filled.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   - result = 0 -&gt; Z
        ///   - result.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.23
        /// </summary>
        void Xor()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: XOR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read register and operand
            uint regValue = ReadIntegerRegister(fi.TargetRegister);
            ulong operand = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Perform XOR operation
            uint result = (uint)(regValue ^ operand);

            // Mask to data type (clears upper bits for BI, BY, H)
            result = MaskToDataType(result, fi.DataType);

            // Write back to register
            WriteIntegerRegister(fi.TargetRegister, result);

            // Update status flags
            SetStatusZS(result, fi.DataType);
        }
    }
}
