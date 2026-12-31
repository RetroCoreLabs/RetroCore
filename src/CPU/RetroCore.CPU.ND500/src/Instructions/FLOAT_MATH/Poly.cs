//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Numerics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// POLY - Polynomial evaluation
        ///
        /// Format: tn POLY &lt;x/r/t&gt;, &lt;m/r/const&gt;, &lt;c(m)/r/t&gt;, ..., &lt;c(0)/r/t&gt;
        ///
        /// Assembly:
        ///   Fn POLY (float polynomial)         Hex 0xFCE0+(n-1)
        ///   Dn POLY (double float polynomial)  Hex 0xFCE4+(n-1)
        ///
        /// Operation: c(m)*x^m + c(m-1)*x^(m-1) + ... + c(1)*x + c(0) -&gt; Rn
        ///
        /// Description:
        ///   Variable-operand instruction: the second operand is the polynomial
        ///   degree m (a constant, 0-255), followed by m+1 coefficient operands
        ///   ordered HIGHEST power first (c(m) .. c(0)). Evaluation uses Horner's
        ///   method; the result goes to float register n from the opcode low bits.
        ///   The old implementation read a 2-operand string-descriptor form that
        ///   does not exist in the manual or the assembler; rewritten 2026-07-09
        ///   to match the manual and the C nd500x emulator (Poly.c).
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Illegal operand specifier (IOS): the degree &lt;m&gt; is not a constant (12.3)
        ///   - Illegal operand value (coefficient count mismatch)
        ///
        /// Data status bits:
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///   FO on overflow (result forced to 0), FU on underflow
        ///
        /// Reference: ND-500 Reference Manual, Chapter 12 (mathematical functions)
        /// </summary>
        void Poly()
        {
            var fi = regs.fetchedInstruction;

            // ND-05.009.4 12.3: "<m> must always be a positive constant less than 256, otherwise an
            // illegal operand specifier trap condition occurs" (trap conditions: "... Illegal
            // operand specifier (IOS)"). Checked before any operand is read; the decoder took no
            // coefficient operands for such a degree (CpuND500.Fetch.cs). nd500x Poly.c does the same.
            if (fi.OperandCount >= 2 && (fi.Operands[1] == null || !fi.Operands[1].IsConstant))
            {
                cpu.TrapIllegalOperand(regs.PC, "POLY degree <m> is not a constant");
                return;
            }

            // x + degree + at least one coefficient
            if (fi.OperandCount < 3)
            {
                // DEBUG: Logger.Log($"ND-500: POLY expects >=3 operands, got {fi.OperandCount}", Logger.LogLevel.Machine);
                return;
            }

            bool isDouble = fi.DataType == DataType.D;

            // Read x. The polynomial is worked out on exact values (7.2.5 / 7.2.6: each operand is
            // +-significand * 2**scale), never through a host float or double, which hold 24 and
            // 53 bits against F's 23 and D's 55.
            ulong xBits = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            if (!isDouble) xBits &= 0xFFFFFFFF;
            ND500ExactFloat.DecodeExact(xBits, isDouble, out bool xNegative, out BigInteger xSignificand, out int xScale);
            BigInteger x = xNegative ? -xSignificand : xSignificand;

            // Degree m from the count operand; m+1 coefficients follow (c(m) first)
            uint degree = (uint)fi.Operands[1].ConstantValue;
            uint coeffCount = degree + 1;
            if (fi.OperandCount < 2 + coeffCount)
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "POLY coefficient count mismatch");
                return;
            }

            // Horner's method on exact values: sum = c(m); sum = sum*x + c(i) for i = m-1..0. The
            // sum is value = sum * 2**sumScale, with no rounding until the end.
            //
            // 12.3 gives the value (<cm>*<x>**m + ... + <c1>*<x> + <c0>) and no rounding rule for
            // the steps. Owner decision 2026-11-24 for the chapter 12 functions: the true value,
            // rounded once by 7.2.7, with the 6.5.1 out-of-range results (largest value with the
            // sign and FO above the range, zero and FU below). What 12.3 calls a trap condition
            // "at an intermediate step" exists only in a machine that rounds each step; that is
            // not modelled, so FO and FU here come from the final value only.
            BigInteger sum = BigInteger.Zero;
            int sumScale = 0;
            for (uint i = 0; i < coeffCount; i++)
            {
                ulong coeffBits = ReadOperandValue(fi.Operands[2 + (int)i], fi.DataType, fi.DataWidth);
                if (!isDouble) coeffBits &= 0xFFFFFFFF;
                ND500ExactFloat.DecodeExact(coeffBits, isDouble, out bool cNegative, out BigInteger cSignificand, out int cScale);
                BigInteger c = cNegative ? -cSignificand : cSignificand;

                if (i > 0)
                {
                    sum *= x;
                    sumScale += xScale;
                }
                if (sum.IsZero)
                {
                    sum = c;
                    sumScale = cScale;
                }
                else if (!c.IsZero)
                {
                    int common = Math.Min(sumScale, cScale);
                    sum = (sum << (sumScale - common)) + (c << (cScale - common));
                    sumScale = common;
                }
            }

            ulong resultBits = ND500ExactFloat.RoundExact(sum, sumScale, isDouble, out uint exc);
            // 12.3 data status bits "floating underflow -> FU, floating overflow -> FO": both
            // are set or cleared by this instruction (nd500x Poly.c does the same).
            regs.ST.FO = (exc & ND500ExactFloat.ExcFo) != 0;
            regs.ST.FU = (exc & ND500ExactFloat.ExcFu) != 0;

            // Write the result (register n from the opcode)
            if (isDouble)
            {
                WriteDoubleRegister(fi.TargetRegister, resultBits);
            }
            else
            {
                WriteFloatRegister(fi.TargetRegister, (uint)resultBits);
            }

            // Update status flags: "The Z and S bits reflect the final result" (12.3). An exponent
            // field of 0 is exactly zero (7.2.5 / 7.2.6).
            int mantissaBits = isDouble ? 54 : 22;
            regs.ST.Z = ((resultBits >> mantissaBits) & 0x1FF) == 0;
            regs.ST.S = ((resultBits >> (mantissaBits + 9)) & 1) != 0;
            // C and O are not in the list of 12.3, so they are reset (6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: POLY at PC={regs.PC:X8} (x: {xBits:X}, degree: {degree} -> result: {result})", Logger.LogLevel.Machine);
        }
    }
}
