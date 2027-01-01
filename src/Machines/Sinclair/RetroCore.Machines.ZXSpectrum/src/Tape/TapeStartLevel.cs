//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// The level at which the first pulse of a tape block is played.
    /// </summary>
    public enum TapeStartLevel
    {
        /// <summary>
        /// The level the tape has then: the opposite of the last pulse before, or low after a pause.
        /// </summary>
        Current = 0,

        /// <summary>
        /// Low, whatever came before.
        /// </summary>
        Low = 1,

        /// <summary>
        /// High, whatever came before.
        /// </summary>
        High = 2,
    }
}
