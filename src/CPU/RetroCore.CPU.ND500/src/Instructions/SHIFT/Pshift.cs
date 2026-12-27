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
        /// PSHIFT - Packed Shift
        /// 
        /// Format: PSHIFT &lt;source/r/BCD=&gt;, &lt;dest/w/BCD=&gt;
        /// 
        /// Operation: &lt;source&gt; -&gt; &lt;dest&gt; (align to dest scaling; optionally round)
        /// 
        /// Description:
        ///   Shifts the decimal point of the source BCD value to match the destination
        ///   scaling factor. This aligns packed decimal values for arithmetic operations.
        /// </summary>
        void Pshift()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteConvert(sourceAscii: false, destAscii: false, round: false);
        }
    }
}
