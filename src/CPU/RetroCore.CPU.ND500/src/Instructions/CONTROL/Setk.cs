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
        /// SETK - Set flag
        /// 
        /// Format: SETK
        /// 
        /// Assembly:
        ///   SETK (set flag) Hex 0xFE02
        /// 
        /// Operation: 1 → K bit of status register
        /// 
        /// Description:
        ///   Set the K (flag) bit of the status register to 1.
        ///   
        ///   The K flag is used for:
        ///   - Signaling between subroutines (RETK returns with K=1)
        ///   - Boolean results (found/not found, success/failure)
        ///   - Conditional returns (IF K RET)
        ///   - Synchronization
        ///   - General-purpose flag
        /// 
        /// Trap conditions: None
        /// 
        /// Data status bits: K set to 1, all others unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 15.11
        /// </summary>
        void Setk()
        {
            regs.ST.K = true;
        }
    }
}
