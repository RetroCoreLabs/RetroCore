//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// DIV2 - Extended Divide (Two Operands)
        ///
        /// Format: t DIV2 &lt;a&gt;,&lt;b&gt;
        ///
        /// Assembly:
        ///   BY DIV2 (byte extended divide)     Hex 0xFC1D
        ///   H DIV2  (halfword extended divide) Hex 0xFC60
        ///   W DIV2  (word extended divide)     Hex 0x005F
        ///   F DIV2  (float extended divide)    Hex 0xFC62
        ///   D DIV2  (double extended divide)   Hex 0xFC63
        ///
        /// Operation: &lt;a&gt; = &lt;a&gt; / &lt;b&gt;
        ///
        /// Description:
        ///   The &lt;a&gt; operand is divided by the &lt;b&gt; operand.
        ///   The result is stored back in the &lt;a&gt; operand location.
        ///   The first operand is both source and destination.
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
        void Div2()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "DIV2 expects 2 operands");
                return;
            }

            // Float/double: a / b -> <a>. Portable path (helpers only): FloatFinish
            // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Storage is raw
            // IEEE-754 (matches the C reference and the validation suite).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

                // A constant destination is refused before the division: DZ and O stay off.
                if (DestinationRefused(fi.Operands[0]))
                {
                    return;
                }

                ulong fr = FloatExactOp('/', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[0], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "DIV2");
                return;
            }

            // Read operand a value (first operand - destination and dividend)
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value (second operand - divisor)
            ulong bValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // A constant destination is refused before the division: DZ and O stay off.
            if (DestinationRefused(fi.Operands[0]))
            {
                return;
            }

            // Check for divide by zero
            if (bValue == 0)
            {
                // DIV2 stores what DIV_INT returns (@002442 -> DIV2_COMM).
                WriteOperandValue(fi.Operands[0], IntegerDivideByZero((uint)aValue, fi.DataType),
                    fi.DataType, fi.DataWidth);
                cpu.TrapDivideByZero(regs.PC, $"DIV2 divide by zero: {DivZeroContext(fi)}");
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

            // Write result back to operand a location (first operand is destination)
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = false; // Division doesn't set carry
            regs.ST.O = overflow;

            // Handle trap conditions (integer overflow)
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "DIV2 integer overflow");
                return;
            }

        }
    }
}
