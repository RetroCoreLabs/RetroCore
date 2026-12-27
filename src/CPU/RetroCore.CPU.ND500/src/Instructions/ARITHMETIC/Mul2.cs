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
        /// MUL2 - Extended Multiply (Two Operands)
        ///
        /// Format: t MUL2 &lt;a&gt;,&lt;b&gt;
        ///
        /// Assembly:
        ///   BY MUL2 (byte extended multiply)     Hex 0xFC1B
        ///   H MUL2  (halfword extended multiply) Hex 0xFC5C
        ///   W MUL2  (word extended multiply)     Hex 0x005B
        ///   F MUL2  (float extended multiply)    Hex 0xFC5E
        ///   D MUL2  (double extended multiply)   Hex 0xFC5F
        ///
        /// Operation: &lt;a&gt; = &lt;a&gt; * &lt;b&gt;
        ///
        /// Description:
        ///   The &lt;a&gt; operand is multiplied by the &lt;b&gt; operand.
        ///   The result is stored back in the &lt;a&gt; operand location.
        ///   The first operand is both source and destination.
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
        /// Reference: ND-500 Reference Manual, Chapter 11 (Extended Arithmetic)
        /// </summary>
        void Mul2()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "MUL2 expects 2 operands");
                return;
            }

            // Float/double: a * b -> <a>. Portable path (helpers only): FloatFinish
            // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Storage is raw
            // IEEE-754 (matches the C reference and the validation suite).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('*', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[0], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "MUL2");
                return;
            }

            // Read operand a value (first operand - destination and source)
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value (second operand - source only)
            ulong bValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform multiplication: a * b
            ulong result = 0;
            bool overflow = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte aByte = (sbyte)(aValue & 0xFF);
                    sbyte bByte = (sbyte)(bValue & 0xFF);
                    int product = aByte * bByte;
                    result = (ulong)(byte)(product & 0xFF);
                    overflow = product < -128 || product > 127;
                }
                break;

                case DataType.H:
                {
                    short aHalf = (short)(aValue & 0xFFFF);
                    short bHalf = (short)(bValue & 0xFFFF);
                    int product = aHalf * bHalf;
                    result = (ulong)(ushort)(product & 0xFFFF);
                    overflow = product < -32768 || product > 32767;
                }
                break;

                case DataType.W:
                {
                    int aWord = (int)(aValue & 0xFFFFFFFF);
                    int bWord = (int)(bValue & 0xFFFFFFFF);
                    long product = (long)aWord * (long)bWord;
                    result = (ulong)(uint)(product & 0xFFFFFFFF);
                    overflow = product < int.MinValue || product > int.MaxValue;
                }
                break;

            }

            // Write result back to operand a location (first operand is destination)
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = false; // Multiplication doesn't set carry
            regs.ST.O = overflow;

            // Handle trap conditions (integer overflow)
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "MUL2 integer overflow");
                return;
            }

        }
    }
}
