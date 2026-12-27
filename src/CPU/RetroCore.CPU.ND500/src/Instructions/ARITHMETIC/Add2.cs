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
        /// ADD2 - Extended Add (Two Operands)
        /// 
        /// Format: t ADD2 &lt;a&gt;,&lt;b&gt;
        ///
        /// Assembly:
        ///   BY ADD2 (byte extended add)     Hex 0xFC17
        ///   H ADD2  (halfword extended add) Hex 0xFC54
        ///   W ADD2  (word extended add)     Hex 0x0053
        ///   F ADD2  (float extended add)    Hex 0xFC56
        ///   D ADD2  (double extended add)   Hex 0xFC57
        ///
        /// Operation: &lt;a&gt; = &lt;a&gt; + &lt;b&gt;
        ///
        /// Description:
        ///   The &lt;a&gt; operand and &lt;b&gt; operand are added together.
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
        ///   - sum = 0 -&gt; Z
        ///   - sum.signbit -&gt; S
        ///   - carry from most significant bit -&gt; C (integer)
        ///   - overflow -&gt; O
        ///   - floating underflow -&gt; FU (float)
        ///   - floating overflow -&gt; FO (float)
        /// 
        /// Reference: ND-500 Reference Manual, Section 11.5
        /// </summary>
        void Add2()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "ADD2 expects 2 operands");
                return;
            }

            // Float and double take the exact path, rounded once (manual 7.2.7) - FloatExactOp.
            // The switch below keeps the integer widths only.
            if (fi.DataType == DataType.F || fi.DataType == DataType.D)
            {
                bool isDouble = fi.DataType == DataType.D;
                ulong fa = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
                ulong fb = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
                ulong fr = FloatExactOp('+', fa, fb, isDouble, out uint fexc);
                WriteOperandValue(fi.Operands[0], fr, fi.DataType, fi.DataWidth);
                FloatArithmeticStatus(fr, fexc, isDouble, "ADD2");
                return;
            }

            // Read operand a value (first operand - destination and source)
            ulong aValue = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Read operand b value (second operand - source only)
            ulong bValue = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Perform addition: a + b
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
                    // C is the UNSIGNED carry out of the MSB (Ref 11.5 "carry from most significant
                    // bit"), NOT the signed sum's bit 8 - the two differ when the operands have
                    // opposite signs (e.g. 0x01 + 0xFF: signed sum 0 -> old bit8=0, but the unsigned
                    // add 0x100 carries). The microcode ADD2 (@0o272 ALU,A+B ST,SAVA) latches the
                    // adder's unsigned carry; CpuND5000UC matches, this engine did not (BUGS.md B23).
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
                    // opposite-sign operands. BUGS.md B23.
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
                    // 0x20000 (bit 32 clear) but the UNSIGNED add is 0x1_00020000 (carry set). The
                    // microcode ADD2 latches the unsigned adder carry; this was the B23 divergence.
                    carry = ((ulong)(uint)aValue + (ulong)(uint)bValue) > 0xFFFFFFFFUL;
                }
                break;

                case DataType.F:
                {
                    ND500Float aFloat = (uint)(aValue & 0xFFFFFFFF);
                    ND500Float bFloat = (uint)(bValue & 0xFFFFFFFF);
                    float aIeee = aFloat.ToIeee754Single();
                    float bIeee = bFloat.ToIeee754Single();
                    float sum = aIeee + bIeee;
                    ND500Float resultFloat = ND500Float.FromIeee754Single(sum);
                    result = resultFloat.Bits;

                    // Check for float overflow/underflow
                    if (float.IsInfinity(sum))
                    {
                        overflow = true;
                    }
                    else if (sum != 0.0f && Math.Abs(sum) < 1e-38f)
                    {
                        // Underflow - result too small to represent
                        cpu.TrapFloatingUnderflow(regs.PC, "ADD2 floating underflow");
                        return;
                    }
                }
                break;

                case DataType.D:
                {
                    ND500Double aDouble = aValue;
                    ND500Double bDouble = bValue;
                    double aIeee = aDouble.ToIeee754Double();
                    double bIeee = bDouble.ToIeee754Double();
                    double sum = aIeee + bIeee;
                    ND500Double resultDouble = ND500Double.FromIeee754Double(sum);
                    result = resultDouble.Bits;

                    // Check for double overflow/underflow
                    if (double.IsInfinity(sum))
                    {
                        overflow = true;
                    }
                    else if (sum != 0.0 && Math.Abs(sum) < 1e-308)
                    {
                        // Underflow - result too small to represent
                        cpu.TrapFloatingUnderflow(regs.PC, "ADD2 floating underflow");
                        return;
                    }
                }
                break;
            }

            // Write result back to operand a location (first operand is destination)
            WriteOperandValue(fi.Operands[0], result, fi.DataType, fi.DataWidth);

            // Update status flags based on result
            regs.ST.Z = (result == 0);
            regs.ST.S = IsNegativeResult(result, fi.DataType);
            regs.ST.C = carry;
            regs.ST.O = overflow;

            // Handle trap conditions
            if (overflow)
            {
                if (fi.DataType == DataType.F || fi.DataType == DataType.D)
                {
                    cpu.TrapFloatingOverflow(regs.PC, "ADD2 floating overflow");
                }
                else
                {
                    cpu.TrapIntegerOverflow(regs.PC, "ADD2 integer overflow");
                }
                return;
            }

        }
    }
}
