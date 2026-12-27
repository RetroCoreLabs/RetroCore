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
        /// NOOP - No operation
        /// 
        /// Format: NOOP
        /// 
        /// Assembly:
        ///   NOOP (no operation) Hex 0x0003
        /// 
        /// Operation: None
        /// 
        /// Description:
        ///   Does nothing. Useful for:
        ///   - Deleting code without removing space
        ///   - Leaving space for future modifications
        ///   - Padding/alignment
        ///   - Timing delays
        ///   - Breakpoints in debugging
        /// 
        /// Trap conditions: None
        /// 
        /// Data status bits: Unaffected
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 15.10
        /// </summary>
        void Noop()
        {
            // Do absolutely nothing - that's the point!
            // PC already advanced by instruction fetch
        }
    }
}
