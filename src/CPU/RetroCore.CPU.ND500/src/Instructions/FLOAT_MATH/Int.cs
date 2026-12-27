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
        /// INT - Integer part (truncated)
        /// 
        /// Format: tn INT &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn INT (float integer part)         Hex 0xFF6C+(n-1)
        ///   Dn INT (double float integer part)  Hex 0xFF98+(n-1)
        /// 
        /// Operation: truncated integer part of &lt;argument&gt; in float format → Rn
        /// 
        /// Description:
        ///   The integer part of the &lt;argument&gt; operand is calculated by truncation
        ///   (removing the fractional part) and stored in the same float format.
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
        /// Reference: ND-500 Reference Manual, Chapter 10.34
        /// </summary>
        void Int()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: INT expects 1 operand, got {fi.OperandCount}", Logger.LogLevel.Machine);
                return;
            }

            // Read and convert argument
            ulong argBits = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);

            // Truncate in the float's own format: clear the fraction bits of the mantissa.
            // No integer step and no host double (ND-05.009.4 10.34: "No rounding is performed").
            ulong resultBits = TruncateFloatToIntegerPart(argBits, fi.DataType != DataType.F);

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

            // DEBUG: Logger.Log($"ND-500: INT instruction implemented at PC={regs.PC:X8} (argument: {argBits:X} -> integer part: {resultBits:X})", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Integer part of an ND-500 float (F) or double (D) bit pattern, truncated toward zero,
        /// returned in the same format (ND-05.009.4 10.34 INT).
        /// </summary>
        /// <remarks>
        /// Value = S * 2**e * M with 0.5 &lt;= M &lt; 1 (7.2.5, 7.2.6), e = exponent field - 256.
        /// The mantissa has n = mb+1 significant bits (the hidden bit and the stored mb bits;
        /// mb = 22 for F, 54 for D), so the value is sig * 2**(e - n) and the number of fraction
        /// bits is n - e.
        /// <list type="bullet">
        /// <item>exponent field 0: exactly zero (7.2.5), result is zero;</item>
        /// <item>e &lt;= 0: magnitude below 1, result is zero (all bits 0);</item>
        /// <item>e &gt;= n: no fraction bits, the pattern is returned unchanged;</item>
        /// <item>otherwise the low (n - e) bits of the significand are cleared. The leading bit
        /// stays, so the exponent needs no change.</item>
        /// </list>
        /// The sign of a result that becomes zero is not given by the manual; zero is returned as
        /// all bits 0, like every other zero result of this CPU.
        /// </remarks>
        public static ulong TruncateFloatToIntegerPart(ulong bits, bool isDouble)
        {
            int mb = isDouble ? 54 : 22;
            int n = mb + 1;
            ulong mantissaMask = (1UL << mb) - 1;
            int expField = (int)((bits >> mb) & 0x1FF);
            if (expField == 0)
            {
                return 0;
            }

            int e = expField - 256;
            if (e <= 0)
            {
                return 0;
            }

            if (e >= n)
            {
                return bits;
            }

            // Fraction bits to clear: n - e. The hidden bit is bit mb of the significand and is
            // never in this range (n - e <= mb because e >= 1), so clearing the stored bits is enough.
            int clear = n - e;
            ulong cleared = bits & ~((1UL << clear) - 1);
            return cleared;
        }
    }
}
