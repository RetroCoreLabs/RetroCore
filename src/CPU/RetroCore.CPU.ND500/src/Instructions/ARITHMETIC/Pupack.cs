//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// PUPACK - Convert Packed BCD to ASCII
        /// 
        /// Format: PUPACK &lt;source/r/BCD=&gt;, &lt;dest/w/ASCII=&gt;
        /// 
        /// Assembly:
        ///   PUPACK  (convert packed to ASCII)         Hex 0xFEB6
        ///   PUPACKR (convert packed to ASCII rounded) Hex 0xFE93
        /// 
        /// Operation: &lt;source&gt; -&gt; &lt;dest&gt;
        /// 
        /// Description:
        ///   Unpack BCD to ASCII; optionally round. Sign determined by SGN in &lt;dest&gt; descriptor.
        ///   Extend with leading ASCII zeros if necessary; parity zero for all digits.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - BCD overflow (BO)
        ///   - Invalid operation (IVO)
        /// 
        /// Data status bits:
        ///   - value after rounding = 0 -&gt; Z
        ///   - value.signbit -&gt; S
        ///   - BCD overflow -&gt; BO
        ///   - BO or IVO -&gt; K
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 17.8 (Convert packed to ASCII)
        /// </summary>
        void Pupack()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteConvert(sourceAscii: false, destAscii: true, round: false);
        }
    }
}
