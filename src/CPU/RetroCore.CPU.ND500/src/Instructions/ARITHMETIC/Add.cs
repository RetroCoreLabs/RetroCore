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
        /// ADD (+) - Add operand to register
        /// 
        /// Format: tn + &lt;operand/r/t&gt;
        /// 
        /// Assembly:
        ///   BYn + (byte add)     Hex 0xFC34 + (n-1)
        ///   Hn +  (halfword add) Hex 0xFC38 + (n-1)
        ///   Wn +  (word add)     Hex 0x0054 + (n-1)
        ///   Fn +  (float add)    Hex 0x0058 + (n-1)
        ///   Dn +  (double add)   Hex 0x005C + (n-1)
        /// 
        /// Operation: Rn + &lt;operand&gt; -&gt; Rn
        /// 
        /// Description:
        ///   The &lt;operand&gt; is added to the contents of the specified register. 
        ///   The result is stored in the register.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   - sum = 0 -&gt; Z
        ///   - sum.signbit -&gt; S
        ///   - carry from most significant bit -&gt; C (integer)
        ///   - overflow -&gt; O
        ///   - floating underflow -&gt; FU (float)
        ///   - floating overflow -&gt; FO (float)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11 (Basic Arithmetic)
        /// </summary>
        void Add()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: ADD expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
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
                ulong fr = FloatExactOp('+', fa, fb, isDouble, out uint fexc);
                if (isDouble)
                {
                    WriteDoubleRegister(fi.TargetRegister, fr);
                }
                else
                {
                    WriteFloatRegister(fi.TargetRegister, (uint)fr);
                }
                FloatArithmeticStatus(fr, fexc, isDouble, "ADD");
                return;
            }

            // Integer addition
            ulong regValue = ReadRegisterValue(fi.TargetRegister, fi.DataType, fi.DataWidth);
            ulong operand = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Perform addition
            ulong result = regValue + operand;

            // Detect carry and overflow
            bool carry = false;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                    carry = (result > 0xFF);
                    overflow = DetectAddOverflow((byte)regValue, (byte)operand, (byte)result, DataType.BY);
                    result &= 0xFF;
                    break;
                case DataType.H:
                    carry = (result > 0xFFFF);
                    overflow = DetectAddOverflow((ushort)regValue, (ushort)operand, (ushort)result, DataType.H);
                    result &= 0xFFFF;
                    break;
                case DataType.W:
                    carry = (result > 0xFFFFFFFF);
                    overflow = DetectAddOverflow((uint)regValue, (uint)operand, (uint)result, DataType.W);
                    result &= 0xFFFFFFFF;
                    break;
            }

            // Mask and write result
            uint maskedResult = MaskToDataType((uint)result, fi.DataType);
            WriteIntegerRegister(fi.TargetRegister, maskedResult);

            // Update status flags
            regs.ST.Z = (maskedResult == 0);
            regs.ST.C = carry;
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
