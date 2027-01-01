//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// The level on the tape while it plays: of the pulse that is given out now, and of the one that would follow.
    /// </summary>
    /// <remarks>
    /// "TZX format", revision 1.20, section 2 "Rules and definitions", calls the second one the "current pulse level":
    /// a pulse is played at it, and after the pulse it is the opposite, "so that a subsequent pulse will produce an
    /// edge". A pause leaves it low, a direct recording leaves it at the last level played.
    /// </remarks>
    public struct TapeSignal
    {
        /// <summary>
        /// The level of the pulse given out now; true is high. This is what the EAR input gets.
        /// </summary>
        public bool Level;

        /// <summary>
        /// The level that a following plain pulse is played at.
        /// </summary>
        public bool NextLevel;
    }
}
