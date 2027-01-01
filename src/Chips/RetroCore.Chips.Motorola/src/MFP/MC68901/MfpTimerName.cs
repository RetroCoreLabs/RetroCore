//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// The four timers of the MC68901.
    /// </summary>
    /// <remarks>
    /// Motorola, MC68901 data sheet, January 1984, section 5, page 5-1: timers A and B have the delay, the event
    /// count and the pulse width measurement mode, timers C and D the delay mode only.
    /// </remarks>
    public enum MfpTimerName
    {
        /// <summary>
        /// Timer A: input TAI, output TAO, interrupt channel 13.
        /// </summary>
        A = 0,

        /// <summary>
        /// Timer B: input TBI, output TBO, interrupt channel 8.
        /// </summary>
        B = 1,

        /// <summary>
        /// Timer C: output TCO, interrupt channel 5.
        /// </summary>
        C = 2,

        /// <summary>
        /// Timer D: output TDO, interrupt channel 4.
        /// </summary>
        D = 3,
    }
}
