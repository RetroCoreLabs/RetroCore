//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// Clrk - Clear K flag
        /// 
        /// Operation: 0 -&gt; K flag
        /// 
        /// Description:
        ///   Clears the K (flag) status bit in the status register.
        ///   The K flag is used for signalling and synchronization.
        /// 
        /// Trap conditions: None
        /// 
        /// Data status bits: K flag cleared
        /// 
        /// Reference: ND-500 Reference Manual
        /// Note: Documentation not found in Chapter 10 - inferred from mnemonic
        /// </summary>
        void Clrk()
        {
            regs.ST.K = false;
        }
    }
}
