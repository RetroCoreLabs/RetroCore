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
        /// TAN - Tangent
        /// 
        /// Format: tn TAN &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn TAN (float tangent)         Hex 0xFF64+(n-1)
        ///   Dn TAN (double float tangent)  Hex 0xFF90+(n-1)
        /// 
        /// Operation: tan(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The trigonometric tangent of &lt;argument&gt; (in radians) is calculated
        ///   and loaded into the specified float or double float register.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO)
        ///   - Floating overflow (FO)
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12 (trigonometric functions)
        /// </summary>
        void Tan()
        {
            // the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("TAN", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.Tan(x, d, out bool ivo);
            FloatMathStore(d, r, ivo, "TAN");
        }
    }
}
