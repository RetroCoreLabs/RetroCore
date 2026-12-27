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
        /// ALOG2 - Binary logarithm (log base 2)
        /// 
        /// Format: tn ALOG2 &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn ALOG2 (float binary logarithm)         Hex 0xFF7C+(n-1)
        ///   Dn ALOG2 (double float binary logarithm)  Hex 0xFFA8+(n-1)
        /// 
        /// Operation: log2(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The base-2 logarithm of &lt;argument&gt; is calculated and loaded
        ///   into the specified float or double float register.
        ///   
        ///   The argument should be positive. Zero or negative values cause
        ///   an invalid operation trap.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO) if argument ≤ 0
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.14
        /// </summary>
        void Alog2()
        {
            // Base 2: the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("ALOG2", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.Alog(x, 2, d, out bool ivo);
            FloatMathStore(d, r, ivo, "ALOG2");
        }
    }
}
