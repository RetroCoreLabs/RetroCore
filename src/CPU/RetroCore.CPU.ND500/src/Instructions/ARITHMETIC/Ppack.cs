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
        /// PPACK - Convert ASCII to Packed BCD
        /// 
        /// Format: PPACK &lt;source/r/ASCII=&gt;, &lt;dest/w/BCD=&gt;
        /// 
        /// Assembly:
        ///   PPACK  (convert ASCII to packed)         Hex 0xFEB5
        ///   PPACKR (convert ASCII to packed rounded) Hex 0xFE92
        /// 
        /// Operation: &lt;source&gt; -&gt; &lt;dest&gt;
        /// 
        /// Description:
        ///   Pack ASCII coded decimal to BCD; optionally round. Unsigned if &lt;dest&gt; bit 26 set;
        ///   otherwise sign from &lt;source&gt;. This instruction converts ASCII decimal numbers to
        ///   packed BCD format for arithmetic operations.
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
        /// Reference: ND-500 Reference Manual, Chapter 17.7 (Convert ASCII to packed)
        /// </summary>
        void Ppack()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteConvert(sourceAscii: true, destAscii: false, round: false);
        }
    }
}
