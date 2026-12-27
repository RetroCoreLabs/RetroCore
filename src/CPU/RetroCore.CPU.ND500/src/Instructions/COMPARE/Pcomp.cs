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
        /// PCOMP - Packed Compare
        /// 
        /// Format: PCOMP &lt;a/r/BCD=&gt;, &lt;b/r/BCD=&gt;
        /// 
        /// Operation: &lt;a&gt; - &lt;b&gt; (result discarded; flags set)
        /// 
        /// Description:
        ///   Compare packed BCD values. Sets status bits from a - b, shifting/zero-extending as
        ///   needed; result is discarded.
        /// 
        /// Data status bits: difference=0 -> Z; difference.signbit -> S; IVO -> K
        /// </summary>
        void Pcomp()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteCompare();
        }
    }
}


