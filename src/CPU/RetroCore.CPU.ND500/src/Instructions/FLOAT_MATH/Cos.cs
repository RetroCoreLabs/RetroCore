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
        /// COS - Cosine
        /// 
        /// Format: tn COS &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn COS (float cosine)         Hex 0xFF60+(n-1)
        ///   Dn COS (double float cosine)  Hex 0xFF8C+(n-1)
        /// 
        /// Operation: cosine(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The trigonometric cosine of &lt;argument&gt; (in radians) is calculated
        ///   and loaded into the specified float or double float register.
        ///   
        ///   The maximum absolute value of &lt;argument&gt; is 65536.0 radians.
        ///   A larger value causes invalid operation trap and result is zero.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Invalid operation (IVO) if |argument| &gt; 65536
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.5 (similar to SIN)
        /// </summary>
        void Cos()
        {
            // the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("COS", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.SinCos(x, true, d, out bool ivo);
            FloatMathStore(d, r, ivo, "COS");
        }
    }
}
