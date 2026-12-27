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
        /// PPACKR - Convert ASCII to Packed BCD (Rounded)
        /// 
        /// Format: PPACKR &lt;source/r/ASCII=&gt;, &lt;dest/w/BCD=&gt;
        /// 
        /// Operation: &lt;source&gt; -&gt; &lt;dest&gt; (rounded to dest scaling)
        /// 
        /// Description:
        ///   Pack ASCII coded decimal to BCD; rounded according to destination
        ///   descriptor scaling. Unsigned if &lt;dest&gt; bit 26 set; otherwise sign
        ///   from &lt;source&gt;.
        /// </summary>
        void Ppackr()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteConvert(sourceAscii: true, destAscii: false, round: true);
        }
    }
}
