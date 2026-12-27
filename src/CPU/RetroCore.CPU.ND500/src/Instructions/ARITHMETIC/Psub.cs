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
        /// PSUB - Packed Subtract
        /// 
        /// Format: PSUB &lt;a/r/BCD=&gt;, &lt;b/r/BCD=&gt;, &lt;c/w/BCD=&gt;
        /// 
        /// Assembly:
        ///   PSUB  (packed subtract)         Hex 0xFEB1
        ///   PSUBR (packed subtract rounded) Hex 0xFE86
        /// 
        /// Operation: &lt;a&gt; - &lt;b&gt; -&gt; &lt;c&gt;
        /// 
        /// Description:
        ///   The &lt;b&gt; operand is subtracted from the &lt;a&gt; operand and the result
        ///   is stored in &lt;c&gt;, scaled to the &lt;c&gt; descriptor. This instruction
        ///   operates on packed BCD (Binary Coded Decimal) data. The result is
        ///   scaled according to the destination descriptor.
        /// 
        /// Trap conditions:
        ///   - Addressing traps
        ///   - BCD overflow (BO)
        ///   - Invalid operation (IVO)
        /// 
        /// Data status bits:
        ///   - difference = 0 -&gt; Z
        ///   - difference.signbit -&gt; S
        ///   - BCD overflow -&gt; BO
        ///   - BO or IVO -&gt; K
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 17.3 (Packed Arithmetic)
        /// </summary>
        void Psub()
        {
            // Chapter 17 as the manual states it; see ND500DecimalUnit.cs.
            DecExecuteArith(DecOp.Sub, false);
        }
    }
}
