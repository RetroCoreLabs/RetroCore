//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// What the board has wired to the transmitter clock input (pin TC) of the MC68901.
    /// </summary>
    /// <remarks>
    /// Motorola, MC68901 data sheet, January 1984, section 2.1.7.4, page 2-5: "This input controls the serial bit
    /// rate of the transmitter. This signal may be supplied by the timer output lines or by an external TTL-level
    /// clock". A clock from outside the chip is not modelled; a timer output is.
    /// </remarks>
    public enum MfpSerialClockSource
    {
        /// <summary>
        /// The board has told the chip of no clock on TC. A character then leaves the transmitter the moment it
        /// reaches the shift register, and no underrun is ever seen.
        /// </summary>
        NotConnected = 0,

        /// <summary>
        /// TC is wired to the output of timer A (pin TAO).
        /// </summary>
        TimerAOutput = 1,

        /// <summary>
        /// TC is wired to the output of timer B (pin TBO).
        /// </summary>
        TimerBOutput = 2,

        /// <summary>
        /// TC is wired to the output of timer C (pin TCO).
        /// </summary>
        TimerCOutput = 3,

        /// <summary>
        /// TC is wired to the output of timer D (pin TDO).
        /// </summary>
        TimerDOutput = 4,
    }
}
