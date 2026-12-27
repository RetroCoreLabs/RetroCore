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
        /// WPCONV - Convert binary word to packed
        ///
        /// Format: Wn WPCONV &lt;dest/w/BCD=&gt;
        ///
        /// Assembly:
        ///   Wn WPCONV (convert binary to packed)        Hex 0xFEB8+(n-1)
        ///
        /// Operation: Rn -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   Convert binary to BCD (Binary Coded Decimal) and store in the destination.
        ///   If the destination scaling is negative, least significant digits are lost;
        ///   extend with zeros as required by scaling. This instruction is part of
        ///   the BCD hardware option and requires proper microprogram loading.
        ///
        /// Trap conditions: Addressing traps, BCD overflow (BO)
        ///
        /// Data status bits:
        ///   value = 0 -&gt; Z
        ///   value.signbit -&gt; S
        ///   BCD field-width overflow -&gt; O (bit 9)
        ///   BCD field-width overflow -&gt; K (bit 8)
        ///
        /// Reference: ND-500 Reference Manual, Chapter 17.10
        /// </summary>
        void Wpconv()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteWpconv();
        }
    }
}
