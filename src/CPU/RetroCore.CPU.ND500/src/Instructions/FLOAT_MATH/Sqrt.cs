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
        /// SQRT - Square root
        /// 
        /// Format: tn SQRT &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn SQRT (float square root)         Hex 0xFCD4+(n-1)
        ///   Dn SQRT (double float square root)  Hex 0xFCD8+(n-1)
        /// 
        /// Operation: sqrt(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The square root of the &lt;argument&gt; operand is calculated and loaded
        ///   into the specified float or double float register.
        ///   
        ///   The argument must be non-negative. A negative argument causes an
        ///   invalid operation trap condition and the result is set to zero.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO) if argument &lt; 0
        ///   - Floating underflow (FU)
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        ///   floating underflow → FU
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.4
        /// </summary>
        void Sqrt()
        {
            // The exactly rounded square root (ND500ExactFloat.Sqrt). SQRTF_1 @020402 sends a
            // negative operand with a nonzero exponent field to IVOZRO; a negative zero does not
            // take that exit.
            if (!FloatMathArgument("SQRT", out ulong x, out bool d))
            {
                return;
            }
            uint high = d ? (uint)(x >> 32) : (uint)x;
            bool ivo = (high & 0x80000000u) != 0 && (high & 0x7FC00000u) != 0;
            ulong r = ND500ExactFloat.Sqrt(x, d);
            FloatMathStore(d, r, ivo, "SQRT");
        }
    }
}
