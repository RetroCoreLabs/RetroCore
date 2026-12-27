//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// MUL (*) - Multiply register by operand
        /// 
        /// Format: tn * &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BYn * (byte multiply)     Hex 0xFC44 + (n-1)
        ///   Hn *  (halfword multiply) Hex 0xFC48 + (n-1)
        ///   Wn *  (word multiply)     Hex 0x006C + (n-1)
        ///   Fn *  (float multiply)    Hex 0x0070 + (n-1)
        ///   Dn *  (double multiply)   Hex 0x0074 + (n-1)
        /// 
        /// Operation: Rn * &lt;operand&gt; -&gt; Rn
        /// 
        /// Description:
        ///   The contents of the specified register are multiplied by the 
        ///   &lt;operand&gt;. The result is stored in the register. For integer 
        ///   types, only the lower part of the result is stored (upper part 
        ///   discarded). Overflow occurs if the result doesn't fit in the 
        ///   register.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   - product = 0 -&gt; Z
        ///   - product.signbit -&gt; S
        ///   - carry from most significant bit -&gt; C (integer)
        ///   - overflow -&gt; O
        ///   - floating underflow -&gt; FU (float)
        ///   - floating overflow -&gt; FO (float)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11 (Basic Arithmetic)
        /// </summary>
        void Multiply()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: MUL expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            if (fi.UsesFloatRegisters)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = isDouble
                    ? ReadDoubleRegister(fi.TargetRegister)
                    : ReadFloatRegister(fi.TargetRegister);
                ulong fb = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('*', fa, fb, isDouble, out uint fexc);
                if (isDouble)
                {
                    WriteDoubleRegister(fi.TargetRegister, fr);
                }
                else
                {
                    WriteFloatRegister(fi.TargetRegister, (uint)fr);
                }
                FloatArithmeticStatus(fr, fexc, isDouble, "MUL");
                return;
            }

            // Integer multiplication
            long regValue = (int)ReadIntegerRegister(fi.TargetRegister);
            long operand = (long)ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Sign extend based on data type
            switch (fi.DataType)
            {
                case DataType.BY:
                    regValue = (sbyte)regValue;
                    operand = (sbyte)operand;
                    break;
                case DataType.H:
                    regValue = (short)regValue;
                    operand = (short)operand;
                    break;
                case DataType.W:
                    regValue = (int)regValue;
                    operand = (int)operand;
                    break;
            }

            // Perform multiplication (signed)
            long product = regValue * operand;

            // Detect overflow
            bool overflow = false;
            bool carry = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                    overflow = (product < sbyte.MinValue || product > sbyte.MaxValue);
                    carry = ((product & 0xFFFFFF00) != 0);
                    break;
                case DataType.H:
                    overflow = (product < short.MinValue || product > short.MaxValue);
                    carry = ((product & 0xFFFF0000) != 0);
                    break;
                case DataType.W:
                    overflow = (product < int.MinValue || product > int.MaxValue);
                    carry = ((product >> 32) != 0);
                    break;
            }

            // Mask and write result (lower part only)
            uint maskedResult = MaskToDataType((uint)product, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, maskedResult);

            // Update status flags
            // Per ND-500 Reference Manual §11.7: MUL sets Z, S, O only - NOT CARRY
            regs.ST.Z = (maskedResult == 0);
            regs.ST.C = false;
            regs.ST.O = overflow;

            // Set sign bit
            bool signBit = false;
            switch (fi.DataType)
            {
                case DataType.BY: signBit = ((maskedResult & 0x80) != 0); break;
                case DataType.H: signBit = ((maskedResult & 0x8000) != 0); break;
                case DataType.W: signBit = ((maskedResult & 0x80000000) != 0); break;
            }
            regs.ST.S = signBit;
        }
    }
}
