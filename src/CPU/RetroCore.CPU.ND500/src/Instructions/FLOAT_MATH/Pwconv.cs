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
        /// PWCONV - Convert packed to binary word
        ///
        /// Format: Wn PWCONV &lt;source/r/BCD=&gt;
        ///
        /// Assembly:
        ///   Wn PWCONV (convert packed to binary)        Hex 0xFEBC+(n-1)
        ///
        /// Operation: &lt;source&gt; -&gt; Rn
        ///
        /// Description:
        ///   Convert BCD (Binary Coded Decimal) to binary and store in the specified
        ///   word register. Fractional part is lost with no rounding. On overflow,
        ///   result is the least significant 32 bits. This instruction is part of
        ///   the BCD hardware option and requires proper microprogram loading.
        ///
        /// Trap conditions: Addressing traps, Integer overflow (O), Invalid operation (IVO)
        ///
        /// Data status bits:
        ///   value = 0 -&gt; Z
        ///   value.signbit -&gt; S
        ///   overflow -&gt; O
        ///   IVO or O -&gt; K
        ///
        /// Reference: ND-500 Reference Manual, Chapter 17.9
        /// </summary>
        void Pwconv()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecutePwconv();
        }
    }
}
