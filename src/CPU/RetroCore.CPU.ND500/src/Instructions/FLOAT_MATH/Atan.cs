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
        /// ATAN - Arc tangent
        /// 
        /// Format: tn ATAN &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn ATAN (float arctangent)         Hex 0xFF6C+(n-1)
        ///   Dn ATAN (double float arctangent)  Hex 0xFF98+(n-1)
        /// 
        /// Operation: arctan(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The trigonometric arctangent of &lt;argument&gt; is calculated and loaded
        ///   into the specified float or double float register.
        ///   
        ///   Result is in range -π/2 to π/2 (radians).
        ///   No domain restrictions (all real numbers valid).
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.8
        /// </summary>
        void Atan()
        {
            // ATAN is ATAN2 against 1.0: the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("ATAN", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.Atan2(x, ND500FloatMath.OneBits(d), d, out bool ivo);
            FloatMathStore(d, r, ivo, "ATAN");
        }
    }
}
