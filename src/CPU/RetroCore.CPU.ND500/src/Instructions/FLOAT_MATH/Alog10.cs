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
        /// ALOG10 - Common logarithm (log base 10)
        /// 
        /// Format: tn ALOG10 &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn ALOG10 (float common logarithm)         Hex 0xFF80+(n-1)
        ///   Dn ALOG10 (double float common logarithm)  Hex 0xFFAC+(n-1)
        /// 
        /// Operation: log10(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The base-10 logarithm of &lt;argument&gt; is calculated and loaded
        ///   into the specified float or double float register.
        ///   
        ///   The argument should be positive. Zero or negative values cause
        ///   an invalid operation trap and result is approximately -5.8×10^76.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO) if argument ≤ 0
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.15
        /// </summary>
        void Alog10()
        {
            // Base 10: the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("ALOG10", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.Alog(x, 10, d, out bool ivo);
            FloatMathStore(d, r, ivo, "ALOG10");
        }
    }
}
