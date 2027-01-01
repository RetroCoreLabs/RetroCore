//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The lines BA and AEC, with which the chip takes the second half of the clock from the processor ([B] 2.4.3).
    /// </summary>
    internal sealed class Vic2BusRequest
    {
        private int _clocksLow;

        // The processor may still write three times after BA went low; the bus is the chip's from the fourth clock on.
        private const int ClocksBeforeTheBusIsFree = 3;

        /// <summary>
        /// True while BA is low.
        /// </summary>
        internal bool BaLow => _clocksLow != 0;

        /// <summary>
        /// True if the chip can have the second half of this clock: BA was low in the three clocks before too.
        /// </summary>
        internal bool Granted => _clocksLow > ClocksBeforeTheBusIsFree;

        /// <summary>
        /// Lets BA go.
        /// </summary>
        internal void Reset()
        {
            _clocksLow = 0;
        }

        /// <summary>
        /// Sets BA for this clock. One clock with BA high and the three clocks count again; that is [no document].
        /// </summary>
        /// <param name="low">
        /// True if anything wants the bus.
        /// </param>
        internal void Set(bool low)
        {
            _clocksLow = low ? (_clocksLow > ClocksBeforeTheBusIsFree ? _clocksLow : _clocksLow + 1) : 0;
        }
    }
}
