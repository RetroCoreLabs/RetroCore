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
        /// INTR - Integer part (rounded)
        /// 
        /// Format: tn INTR &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn INTR (float integer part rounded)         Hex 0xFF6D+(n-1)
        ///   Dn INTR (double float integer part rounded)  Hex 0xFF99+(n-1)
        /// 
        /// Operation: rounded integer part of &lt;argument&gt; in float format → Rn
        /// 
        /// Description:
        ///   The integer part of the &lt;argument&gt; operand is calculated with rounding
        ///   (according to the current rounding mode) and stored in the same float format.
        ///   The result maintains the same precision as the input.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Floating overflow (FO)
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 10.35
        /// </summary>
        void Intr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: INTR expects 1 operand, got {fi.OperandCount}", Logger.LogLevel.Machine);
                return;
            }

            // Read and convert argument
            ulong argBits = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // 10.35 "The result is rounded": the 7.2.7 rule applied at the integer position, a half
            // goes to the even neighbour in the ND-5000, so 0.5 gives 0, 1.5 gives 2, 2.5 gives 2, and away
            // from zero in the ND-500, so 0.5 gives 1 and 2.5 gives 3. Worked on the exact operand (ND500ExactFloat.RoundToInteger), no host float:
            // an IEEE single has 24 bits against the F format's 23, an IEEE double 53 against D's 55.
            bool isDouble = fi.DataType == DataType.D;
            System.Numerics.BigInteger magnitude = ND500ExactFloat.RoundToInteger(isDouble ? argBits : (argBits & 0xFFFFFFFF), isDouble, cpu.Generation == Servicer.Nd500Generation.ND500, out bool negative);
            ulong resultBits = ND500ExactFloat.FromExact(negative, magnitude, 0, isDouble);

            // Write result back to register
            if (fi.DataType == DataType.F)
            {
                WriteFloatRegister(fi.TargetRegister, (uint)resultBits);
            }
            else
            {
                WriteDoubleRegister(fi.TargetRegister, resultBits);
            }

            // Update status flags
            if (fi.DataType == DataType.F)
            {
                ND500Float resultFloat = (uint)resultBits;
                regs.ST.Z = resultFloat.IsZero;
                regs.ST.S = resultFloat.IsNegative;
            }
            else
            {
                ND500Double resultDouble = resultBits;
                regs.ST.Z = resultDouble.IsZero;
                regs.ST.S = resultDouble.IsNegative;
            }

            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: INTR instruction implemented at PC={regs.PC:X8} (argument: {argBits:X} -> rounded integer part: {resultBits:X})", Logger.LogLevel.Machine);
        }
    }
}
