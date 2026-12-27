//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.CPU.ND500.CpuND500;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// ADD3 - Extended Add (Three Operands)
        /// 
        /// Format: tn ADD3 &lt;a/r/t&gt;, &lt;b/r/t&gt;, &lt;c/w/t&gt;
        /// 
        /// Assembly:
        ///   BYn ADD3 (byte extended add)     Hex 0xFC44 + (n-1)
        ///   Hn ADD3  (halfword extended add) Hex 0xFC48 + (n-1)
        ///   Wn ADD3  (word extended add)     Hex 0x006C + (n-1)
        ///   Fn ADD3  (float extended add)    Hex 0x0070 + (n-1)
        ///   Dn ADD3  (double extended add)   Hex 0x0074 + (n-1)
        /// 
        /// Operation: &lt;a&gt; + &lt;b&gt; -&gt; &lt;c&gt;
        /// 
        /// Description:
        ///   The &lt;a&gt; operand is added to the &lt;b&gt; operand and the result is stored
        ///   in the &lt;c&gt; operand location. This is a three-operand version that allows
        ///   addition without affecting any register contents.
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
        /// Reference: ND-500 Reference Manual, Chapter 11 (Extended Arithmetic)
        /// </summary>
        void Add3()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "ADD3 expects 3 operands");
                return;
            }

            // Float/double: a + b -> <c>. Portable path (helpers only): FloatFinish
            // sets Z,S / clears C,O (rule 4040) / sets+traps FU,FO. Storage is raw
            // IEEE-754 (matches the C reference and the validation suite).
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                // Exact and rounded once (manual 7.2.7), not host arithmetic - FloatExactOp.
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('+', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[2], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "ADD3");
                return;
            }

            // Read operand a value
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value
            ulong bValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform integer addition: a + b
            ulong result = 0;
            bool overflow = false;
            bool carry = false;

            switch (fi.DataType)
            {
                case DataType.BY:
                {
                    sbyte aByte = (sbyte)(aValue & 0xFF);
                    sbyte bByte = (sbyte)(bValue & 0xFF);
                    int sum = aByte + bByte;
                    result = (ulong)(byte)(sum & 0xFF);
                    overflow = sum < -128 || sum > 127;
                    // C is the UNSIGNED carry out of the MSB, not the signed sum's bit-8. The old
                    // `(sum & 0x100)` test reads 0 for opposite-sign operands (e.g. 0x01 + 0xFF: signed
                    // sum 0) even though the unsigned adder carries. Same B23 divergence Add2.cs fixed
                    // (the B30 ADD2 carve settled the unsigned carry is hardware-correct); Add3 was missed.
                    carry = ((uint)(byte)aValue + (uint)(byte)bValue) > 0xFF;
                }
                break;

                case DataType.H:
                {
                    short aHalf = (short)(aValue & 0xFFFF);
                    short bHalf = (short)(bValue & 0xFFFF);
                    int sum = aHalf + bHalf;
                    result = (ulong)(ushort)(sum & 0xFFFF);
                    overflow = sum < -32768 || sum > 32767;
                    // Unsigned carry-out (see the BY case): the old signed bit-16 test is wrong for
                    // opposite-sign operands. B23-class, matching the committed Add2.cs fix.
                    carry = ((uint)(ushort)aValue + (uint)(ushort)bValue) > 0xFFFF;
                }
                break;

                case DataType.W:
                {
                    int aWord = (int)(aValue & 0xFFFFFFFF);
                    int bWord = (int)(bValue & 0xFFFFFFFF);
                    long sum = (long)aWord + (long)bWord;
                    result = (ulong)(uint)(sum & 0xFFFFFFFF);
                    overflow = sum < int.MinValue || sum > int.MaxValue;
                    // Unsigned carry-out (see the BY case): 0x20801 + 0xFFFFF7FF has a signed sum of
                    // 0x20000 (bit 32 clear) but the UNSIGNED add is 0x1_00020000 (carry set). B23-class,
                    // matching the committed Add2.cs fix.
                    carry = ((ulong)(uint)aValue + (ulong)(uint)bValue) > 0xFFFFFFFFUL;
                }
                break;

            }

            // Write result to operand c location
            WriteOperandValue(fi.Operands[2], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = carry;
            regs.ST.O = overflow;

            // Handle trap conditions (integer overflow)
            if (overflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "ADD3 integer overflow");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: ADD3 instruction implemented at PC={regs.PC:X8} (a: {aValue:X}, b: {bValue:X} -> result: {result:X})", Logger.LogLevel.Machine);
        }
    }
}
