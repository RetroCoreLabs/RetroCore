//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// ABS - Absolute value
        /// 
        /// Format: tn ABS
        /// 
        /// Assembly:
        ///   BYn ABS (byte absolute value)  Hex 0xFE10 + (n-1)
        ///   Hn  ABS (halfword absolute value) Hex 0xFE14 + (n-1)
        ///   Wn  ABS (word absolute value)  Hex 0x0098 + (n-1)
        ///   Fn  ABS (float absolute value) Hex 0x009C + (n-1)
        ///   Dn  ABS (double absolute value) Hex 0x00A0 + (n-1)
        /// 
        /// Operation: |Rn| -&gt; Rn
        /// 
        /// Description:
        ///   The absolute value of the contents of the specified register is 
        ///   computed and stored back in the register. For integer types, this 
        ///   is done by taking the two's complement if the value is negative.
        ///   For floating point types, this is done by clearing the sign bit.
        ///   Byte and halfword absolute value will clear the upper part of the register.
        /// 
        /// Trap conditions: None
        /// 
        /// Data status bits:
        ///   - result = 0 -&gt; Z
        ///   - result.signbit -&gt; S (normally false, but true if overflow on min negative)
        ///   - O set if greatest negative integer negated (overflow)
        ///   - C is not affected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.15
        /// </summary>
        void Abs()
        {
            var fi = regs.fetchedInstruction;

            // Read current register value
            ulong value = fi.UsesFloatRegisters
                ? (fi.DataType == DataType.F ? ReadFloatRegister(fi.TargetRegister) : ReadDoubleRegister(fi.TargetRegister))
                : ReadRegisterValue(fi.TargetRegister, fi.DataType, fi.DataWidth);

            ulong result = value;
            bool isMinNegative = false;

            if (!fi.UsesFloatRegisters)
            {
                // Integer types: negate if negative (two's complement)
                // Per ND-500 Reference Manual §10.15: Overflow occurs when negating greatest negative integer
                bool isNegative = false;

                switch (fi.DataType)
                {
                    case DataType.BY:
                        isNegative = ((value & 0x80) != 0);
                        isMinNegative = ((value & 0xFF) == 0x80);  // -128
                        break;
                    case DataType.H:
                        isNegative = ((value & 0x8000) != 0);
                        isMinNegative = ((value & 0xFFFF) == 0x8000);  // -32768
                        break;
                    case DataType.W:
                        isNegative = ((value & 0x80000000) != 0);
                        isMinNegative = ((value & 0xFFFFFFFF) == 0x80000000);  // -2147483648
                        break;
                }

                if (isNegative)
                {
                    result = (~value + 1);
                    // Mask to data type and clear upper bits for BY/H
                    result = MaskToDataType((uint)result, fi.DataType);
                }

                WriteIntegerRegister(fi.TargetRegister, (uint)result);

                // Set overflow flag if MIN_INT was negated (result stays negative due to overflow)
                regs.ST.O = isMinNegative;
            }
            else
            {
                // Floating point: clear sign bit
                if (fi.DataType == DataType.F)
                {
                    result = value & 0x7FFFFFFF;  // Clear sign bit
                    WriteFloatRegister(fi.TargetRegister, (uint)result);
                }
                else // DataType.D
                {
                    result = value & 0x7FFFFFFFFFFFFFFFul;  // Clear sign bit
                    WriteDoubleRegister(fi.TargetRegister, result);
                }

                // The float list names only Z and S, so O is reset here; the integer path
                // above names O and sets it. manual 6.5.1: a data status bit the instruction's list does not name is reset
                regs.ST.O = false;
            }

            // Update status flags. C is named by neither list, so it is reset:
            // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.C = false;
            regs.ST.Z = (result == 0);
            // S comes from the RESULT sign bit, NOT a forced 0. ADJUDICATED against the real B30
            // microcode: the ABS completion word @000264
            //   "C,ALU ALU,A-B ... A,SC14 B,SC5 D,ALU,REG37 ST,SAVA ... G,OOPS"
            // (and the float ABSF @000265 "ALU,ANDCA ... ST,SAVA") latches the four data-status bits
            // from the result via ST,SAVA - so S = result.signbit. The manual §10.15 "0 -> S" prose is
            // WRONG (same class of manual/microcode disagreement as getbf/comp2/SMOVE-Z). For every
            // NORMAL ABS the result is non-negative so S=0; the ONLY case S=1 is the greatest-negative
            // integer negated (INT_MIN), whose two's-complement result KEEPS bit(width-1) set. For the
            // float path the sign bit was cleared, so result.signbit (isMinNegative stays false) = 0.
            regs.ST.S = isMinNegative;
        }
    }
}
