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
        /// AXI - A to the I'th Power (Floating Point Exponentiation)
        /// 
        /// Format: tn AXI &lt;a/r/t&gt;, &lt;i/r/W&gt;
        /// 
        /// Assembly:
        ///   Fn AXI (float A to the I'th power)         Hex 0xFCC0 + (n-1)
        ///   Dn AXI (double float A to the I'th power)  Hex 0xFCC4 + (n-1)
        /// 
        /// Operation: &lt;a&gt;**&lt;i&gt; -&gt; Rn
        /// 
        /// Description:
        ///   The floating-point operand &lt;a&gt; is raised to the power of the integer
        ///   operand &lt;i&gt; and the result is stored in the specified floating-point
        ///   register. The exponent &lt;i&gt; must be an integer value. This instruction
        ///   is optimized for integer exponents and is more efficient than using
        ///   general floating-point exponentiation functions.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Floating overflow (FO)
        ///   - Floating underflow (FU)
        ///   - Invalid operation (IVO)
        /// 
        /// Data status bits:
        ///   - result = 0 -&gt; Z
        ///   - result.signbit -&gt; S
        ///   - floating underflow -&gt; FU
        ///   - floating overflow -&gt; FO
        ///   - invalid operation -&gt; IVO
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.1 (Mathematical Functions)
        /// </summary>
        void Axi()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "AXI expects 2 operands");
                return;
            }

            if (!fi.UsesFloatRegisters)
            {
                cpu.TrapInstructionSequenceError(regs.PC, "AXI requires floating-point register");
                return;
            }

            // Read floating-point operand a and integer operand i
            ulong floatA = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            int exponentI = (int)ReadOperandValue(fi.Operands[1], DataType.W, 4);

            // What ND-05.009.4 says: 12.1 "When <i> is zero, the result is one"; "A negative value
            // of <i> and the value of <a> equal to zero causes an illegal operand value trap
            // condition and the result is set to the largest possible floating point number";
            // traps FO, FU, IOV. 6.5.1 FO: "The largest possible floating point value will be
            // stored in the destination, with the sign of the result". 7.2.7: "After a floating
            // point operation, the result is normalized and the full mantissa is checked for
            // rounding" (G=1 and (St=1 or L=1) adds one).
            // NOT DOCUMENTED (open, docs/CORPUS-FAILURES.md "Part 2", nd-lang docs/BUGS.md H21):
            // HOW the power is formed - the square-and-multiply loop, double precision for an F
            // operand, the reciprocal first for a negative <i>, one rounding to single at the end.
            // The manual gives no algorithm, so the last bit of F AXI for a large <i> is not
            // settled by it. The steps were taken from the control store, which is not evidence
            // (no working microcode CPU confirms the reading):
            // CONT-STORE-10611 (F AXI enters at 225B and jumps to 1553B) works in DOUBLE all the
            // way, on the FPU:
            //   1554B/1611B  n = 0 gives 1.0
            //   1555B/1614B  a = 0 gives 0 (with a negative n the illegal operand value of 12.1)
            //   1561B        acc := 1.0; a negative n first takes the reciprocal of a through the
            //                divide sequence 1604B-1610B (the FPU's double divide)
            //   1563B-1571B  bit 0 of n tested; when set acc := a * acc (DOUBLE EX,MUL 1565B);
            //                n shifted (EX,SHL 1567B); when n is not yet 0, a := a * a (1571B)
            //   1566B/1572B  a floating overflow leaves the loop for 1575B-1602B, which store the
            //                largest value with the sign
            //   1603B        EX,DTOFR, double to single with rounding (the same FPU step as
            //                D FCONR, ND500ExactFloat.DoubleToSingleRounded)
            // The double multiply and divide are ND500ExactFloat.Op, the ones D MUL and D DIV run
            // here (rounded once by 7.2.7). The FPU's own multiply rounding is not shown bit by
            // bit in any document read (NEC-01 page 69 breaks off at "In multiplications,
            // some..."): an open question for every D MUL, not for AXI alone. Whether the FO of
            // the square formed at 1571B in the same word as the jump on n = 0 counts on the last
            // pass was not worked through, so the last square is not formed. D AXI (entry 226B)
            // was not read; it runs the same loop without the final conversion.
            // This replaced host Math.Pow / float and double loops (53 bits for 55, and a host
            // float rounding at the 24th significant bit). Ported from nd500x commit 48da050.
            bool isDouble = fi.DataType != DataType.F;
            ulong baseD = isDouble ? floatA : ND500ExactFloat.SingleToDouble((uint)(floatA & 0xFFFFFFFF));
            bool baseZero = ((baseD >> 54) & 0x1FF) == 0;     // 7.2.6: exponent 0 is zero
            bool baseNegative = (baseD >> 63) != 0;
            uint exc = 0;
            ulong acc;
            bool invalidOperation = false;

            if (exponentI == 0)
            {
                acc = ND500ExactFloat.DoubleOne;
            }
            else if (baseZero)
            {
                // Manual 12.1: "A negative value of <i> and the value of <a> equal to zero causes
                // an illegal operand value trap condition and the result is set to the largest
                // possible floating point number".
                invalidOperation = exponentI < 0;
                acc = 0;
            }
            else
            {
                uint n = (uint)exponentI;
                if (exponentI < 0)
                {
                    baseD = ND500ExactFloat.Op('/', ND500ExactFloat.DoubleOne, baseD, true, out uint divExc);
                    exc |= divExc;
                    n = 0u - n;                                // |n|, also for -2**31
                }

                acc = ND500ExactFloat.DoubleOne;
                while ((exc & ND500ExactFloat.ExcFo) == 0)
                {
                    if ((n & 1u) != 0)
                    {
                        acc = ND500ExactFloat.Op('*', baseD, acc, true, out uint mulExc);
                        exc |= mulExc;
                        if ((exc & ND500ExactFloat.ExcFo) != 0)
                        {
                            break;
                        }
                    }

                    n >>= 1;
                    if (n == 0)
                    {
                        break;
                    }

                    baseD = ND500ExactFloat.Op('*', baseD, baseD, true, out uint sqExc);
                    exc |= sqExc;
                }

                if ((exc & ND500ExactFloat.ExcFo) != 0)
                {
                    // 1575B-1602B: the largest value with the sign of the result, which is
                    // negative for a negative a and an odd n.
                    bool negative = baseNegative && (((uint)exponentI & 1u) != 0);
                    acc = ND500ExactFloat.Largest(negative, true);
                    exc &= ~ND500ExactFloat.ExcFu;
                }
            }

            ulong floatResult;
            if (invalidOperation)
            {
                // The largest number: sign 0, exponent field 511, mantissa all ones.
                floatResult = ND500ExactFloat.Largest(false, isDouble);
            }
            else if (isDouble)
            {
                floatResult = acc;
            }
            else if ((exc & ND500ExactFloat.ExcFo) != 0)
            {
                floatResult = acc >> 32;                       // the largest single with the sign
            }
            else
            {
                floatResult = ND500ExactFloat.DoubleToSingleRounded(acc, out uint cvtExc);   // 1603B
                exc |= cvtExc;
            }

            // Write result to floating-point register
            WriteRegisterValue(fi.TargetRegister, floatResult, fi.DataType, fi.DataWidth);

            // Z and S from the result; FO and FU set and trapped as for every float operation
            // (6.5.1); C and O are not named, so they are reset.
            FloatArithmeticStatus(floatResult, exc, isDouble, "AXI", underflowIsZero: true);

            if (invalidOperation)
            {
                cpu.TrapIllegalOperandValue(regs.PC, "AXI negative exponent with a zero base");
            }
        }
    }
}
