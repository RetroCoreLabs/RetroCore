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
        /// DIV3 - Extended Divide (Three Operands)
        /// 
        /// Format: tn DIV3 &lt;a/r/t&gt;, &lt;b/r/t&gt;, &lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   BYn DIV3 (byte extended divide)     Hex 0xFC74 + (n-1)
        ///   Hn DIV3  (halfword extended divide) Hex 0xFC78 + (n-1)
        ///   Wn DIV3  (word extended divide)     Hex 0x00B4 + (n-1)
        ///   Fn DIV3  (float extended divide)    Hex 0x00B8 + (n-1)
        ///   Dn DIV3  (double extended divide)   Hex 0x00BC + (n-1)
        /// 
        /// Operation: &lt;a&gt; / &lt;b&gt; -&gt; &lt;c&gt;
        /// 
        /// Description:
        ///   The &lt;a&gt; operand is divided by the &lt;b&gt; operand and the quotient
        ///   is stored in the &lt;c&gt; operand location. This is a three-operand
        ///   version that allows division without affecting any register contents.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Integer overflow (O)
        ///   - Divide by zero (DZ)
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   - quotient = 0 -&gt; Z
        ///   - quotient.signbit -&gt; S
        ///   - overflow -&gt; O
        ///   - divisor = 0 -&gt; DZ
        ///   - floating underflow -&gt; FU (float)
        ///   - floating overflow -&gt; FO (float)
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 11 (Extended Arithmetic)
        /// </summary>
        void Div3()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "DIV3 expects 3 operands");
                return;
            }

            // Float/double: a / b -> <c>. Portable path (helpers only): FloatFinish
            // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Storage is raw
            // IEEE-754 (matches the C reference and the validation suite).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

                // A constant cannot take the quotient.
                if (QuotientRefused(fi.Operands[2], ((fb >> (isDouble ? 54 : 22)) & 0x1FF) == 0))
                {
                    return;
                }

                ulong fr = FloatExactOp('/', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[2], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "DIV3");
                return;
            }

            // Read operand a value (dividend)
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value (divisor)
            ulong bValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // A constant cannot take the quotient.
            if (QuotientRefused(fi.Operands[2], bValue == 0))
            {
                return;
            }

            // Check for divide by zero
            if (bValue == 0)
            {
                // DIV3 stores what DIV_INT returns (@002464 -> DIV3_COMM).
                WriteOperandValue(fi.Operands[2], IntegerDivideByZero((uint)aValue, fi.DataType),
                    fi.DataType, fi.DataWidth);
                cpu.TrapDivideByZero(regs.PC, $"DIV3 divide by zero: {DivZeroContext(fi)}");
                return;
            }

            // Perform division: a / b
            ulong result = 0;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte aByte = (sbyte)(aValue & 0xFF);
                    sbyte bByte = (sbyte)(bValue & 0xFF);
                    int quotient = aByte / bByte;
                    result = (ulong)(byte)(quotient & 0xFF);
                    overflow = quotient < -128 || quotient > 127;
                }
                break;

                case DataType.H:
                {
                    short aHalf = (short)(aValue & 0xFFFF);
                    short bHalf = (short)(bValue & 0xFFFF);
                    int quotient = aHalf / bHalf;
                    result = (ulong)(ushort)(quotient & 0xFFFF);
                    overflow = quotient < -32768 || quotient > 32767;
                }
                break;

                case DataType.W:
                {
                    int aWord = (int)(aValue & 0xFFFFFFFF);
                    int bWord = (int)(bValue & 0xFFFFFFFF);
                    long quotient = (long)aWord / (long)bWord;
                    result = (ulong)(uint)(quotient & 0xFFFFFFFF);
                    overflow = quotient < int.MinValue || quotient > int.MaxValue;
                }
                break;

            }

            // Write quotient to operand c location
            WriteOperandValue(fi.Operands[2], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = false; // Division doesn't set carry
            regs.ST.O = overflow;

            // Handle trap conditions (integer overflow)
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "DIV3 integer overflow");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: DIV3 instruction implemented at PC={regs.PC:X8} (dividend: {aValue:X}, divisor: {bValue:X} -> quotient: {result:X})", Logger.LogLevel.Machine);
        }
    }
}
