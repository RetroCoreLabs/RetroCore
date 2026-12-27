//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// PUPACKR - Convert Packed BCD to ASCII (Rounded)
        /// 
        /// Format: PUPACKR &lt;source/r/BCD=&gt;, &lt;dest/w/ASCII=&gt;
        /// 
        /// Operation: &lt;source&gt; -&gt; &lt;dest&gt; (rounded to dest scaling)
        /// 
        /// Description:
        ///   Unpack BCD to ASCII; rounded according to destination descriptor
        ///   scaling. Sign determined by SGN in &lt;dest&gt; descriptor.
        /// </summary>
        void Pupackr()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteConvert(sourceAscii: false, destAscii: true, round: true);
        }
    }
}
