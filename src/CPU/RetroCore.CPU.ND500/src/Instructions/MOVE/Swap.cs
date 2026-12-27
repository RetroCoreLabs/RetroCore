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
        /// Swap - Exchange contents of two operands
        /// 
        /// Format: t SWAP &lt;op1/rw/t&gt;,&lt;op2/rw/t&gt;
        /// 
        /// Assembly:
        ///   BI SWAP (bit swap)           Hex 0xFC0D
        ///   BY SWAP (byte swap)          Hex 0xFCBE
        ///   H  SWAP (halfword swap)      Hex 0xFCBF
        ///   W  SWAP (word swap)          Hex 0x0052
        ///   F  SWAP (float swap)         Hex 0xFCDC
        ///   D  SWAP (double float swap)  Hex 0xFCDD
        /// 
        /// Operation: &lt;op1&gt; ::= &lt;op2&gt;
        /// 
        /// Description:
        ///   The contents of the first operand are stored in the second, and 
        ///   the original contents of the second operand are stored in the first. 
        ///   The operands are assumed to have the same data type.
        /// 
        /// Trap conditions: Addressing traps
        /// 
        /// Data status bits:
        ///   original contents of &lt;op1&gt; = 0 -&gt; Z
        ///   original contents of &lt;op1&gt;.signbit -&gt; S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.8
        /// </summary>
        void Swap()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: Swap expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read both operands
            ulong value1 = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong value2 = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Write swapped values
            WriteOperandValue(fi.Operands[0], value2, fi.DataType, fi.DataWidth);
            WriteOperandValue(fi.Operands[1], value1, fi.DataType, fi.DataWidth);

            // Status flags based on original contents of op1
            SetStatusZS(value1, fi.DataType);
        }
    }
}
