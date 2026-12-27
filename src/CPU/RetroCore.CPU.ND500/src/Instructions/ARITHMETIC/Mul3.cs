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
        /// MUL3 - Extended Multiply (Three Operands)
        /// 
        /// Format: tn MUL3 &lt;a/r/t&gt;, &lt;b/r/t&gt;, &lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   BYn MUL3 (byte extended multiply)     Hex 0xFC64 + (n-1)
        ///   Hn MUL3  (halfword extended multiply) Hex 0xFC68 + (n-1)
        ///   Wn MUL3  (word extended multiply)     Hex 0x009C + (n-1)
        ///   Fn MUL3  (float extended multiply)    Hex 0x00A0 + (n-1)
        ///   Dn MUL3  (double extended multiply)   Hex 0x00A4 + (n-1)
        /// 
        /// Operation: &lt;a&gt; * &lt;b&gt; -&gt; &lt;c&gt;
        /// 
        /// Description:
        ///   The &lt;a&gt; operand is multiplied by the &lt;b&gt; operand and the result
        ///   is stored in the &lt;c&gt; operand location. This is a three-operand
        ///   version that allows multiplication without affecting any register contents.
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
        void Mul3()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "MUL3 expects 3 operands");
                return;
            }

            // Float/double: a * b -> <c>. Portable path (helpers only): FloatFinish
            // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Storage is raw
            // IEEE-754 (matches the C reference and the validation suite).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('*', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[2], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "MUL3");
                return;
            }

            // Read operand a value
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value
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

            // Write result to operand c location
            WriteOperandValue(fi.Operands[2], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = false; // Multiplication doesn't set carry
            regs.ST.O = overflow;

            // Handle trap conditions (integer overflow)
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "MUL3 integer overflow");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: MUL3 instruction implemented at PC={regs.PC:X8} (a: {aValue:X}, b: {bValue:X} -> result: {result:X})", Logger.LogLevel.Machine);
        }
    }
}
