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
        /// UMUL - Unsigned Multiply with Overflow to Register
        /// 
        /// Format: Wn UMUL &lt;a/r/t&gt;,&lt;b/r/t&gt;,&lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   Wn UMUL (word unsigned multiply) Hex 0xFC80 + (n-1)
        /// 
        /// Operation:
        ///   &lt;a&gt; * &lt;b&gt; -&gt; &lt;c&gt;
        ///   overflow part -&gt; Rn
        /// 
        /// Description:
        ///   The operands are treated as unsigned. The &lt;a&gt; operand is multiplied 
        ///   by the &lt;b&gt; operand, and the product is stored in &lt;c&gt;. The upper half 
        ///   of the double-length result is stored in the specified register. Byte 
        ///   and halfword constants are sign-extended and treated as unsigned. 
        ///   Integer overflow occurs when the upper part differs from zero.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        /// 
        /// Data status bits:
        ///   - product = 0 -&gt; Z
        ///   - product.signbit -&gt; S
        ///   - overflow -&gt; O
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11.15
        /// </summary>
        void Umul()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: UMUL expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands as unsigned
            uint a = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            uint b = (uint)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // Perform unsigned multiplication (64-bit result)
            ulong product = (ulong)a * (ulong)b;

            // Lower 32 bits go to destination
            uint lowerHalf = (uint)(product & 0xFFFFFFFF);

            // Upper 32 bits go to register
            uint upperHalf = (uint)(product >> 32);

            // Write results (unsigned word)
            WriteOperandValue(fi.Operands[2], lowerHalf, DataType.W, 4);
            WriteIntegerRegister(fi.TargetRegister, upperHalf);

            // Update status flags
            // UMUL names Z, S and O; C is not named and is reset (manual 6.5.1).
            regs.ST.C = false;
            regs.ST.Z = (lowerHalf == 0);
            regs.ST.S = ((lowerHalf & 0x80000000) != 0);
            regs.ST.O = (upperHalf != 0);  // Overflow if upper half is non-zero
        }
    }
}
