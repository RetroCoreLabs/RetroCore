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
        /// EXP - Exponential (e^x)
        /// 
        /// Format: tn EXP &lt;argument/r/t&gt;
        /// 
        /// Assembly:
        ///   Fn EXP (float exponential)         Hex 0xFF68+(n-1)
        ///   Dn EXP (double float exponential)  Hex 0xFF94+(n-1)
        /// 
        /// Operation: e^(&lt;argument&gt;) → Rn
        /// 
        /// Description:
        ///   The exponential function (e to the power of &lt;argument&gt;) is
        ///   calculated and loaded into the specified float or double float register.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Floating overflow (FO) if result too large
        ///   - Floating underflow (FU) if result too small
        /// 
        /// Data status bits:
        ///   result = 0 → Z
        ///   result.signbit → S
        ///   floating overflow → FO
        ///   floating underflow → FU
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 12.9
        /// </summary>
        void Exp()
        {
            // the true value rounded once by the 7.2.7 rule (ND-05.009.4 chapter 12, owner decision 2026-11-24), computed by ND500FloatMath, not the host library.
            if (!FloatMathArgument("EXP", out ulong x, out bool d))
            {
                return;
            }
            ulong r = ND500FloatMath.Exp(x, d, out bool ivo);
            FloatMathStore(d, r, ivo, "EXP");
        }
    }
}
