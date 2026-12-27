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
        /// ASIN - Arc sine
        /// 
        /// Format: tn ASIN &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn ASIN (float arcsine)         Hex 0xFF5C+(n-1)
        ///   Dn ASIN (double float arcsine)  Hex 0xFF88+(n-1)
        /// 
        /// Operation: arcsin(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The trigonometric arcsine of &lt;argument&gt; is calculated and loaded
        ///   into the specified float or double float register.
        ///   
        ///   Result is in range -π/2 to π/2 (radians).
        ///   Argument should be in range -1 to +1, otherwise invalid operation
        ///   trap occurs and result is zero.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO) if |argument| &gt; 1
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.6
        /// </summary>
        void Asin()
        {
            // the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("ASIN", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.AsinAcos(x, false, d, out bool ivo);
            FloatMathStore(d, r, ivo, "ASIN");
        }
    }
}
