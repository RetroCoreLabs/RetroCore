//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// The PC or the DSP program reached a part of the Sound Blaster 2.0 that no source shows well
    /// enough to build: the card stops loudly instead of answering with a made-up value.
    /// </summary>
    /// <remarks>
    /// Every case is listed in Nuget/BUGS.md under the Sound Blaster 2.0 rows.
    /// </remarks>
    public sealed class SoundBlaster20NotModeledException : Exception
    {
        /// <summary>
        /// Builds the exception.
        /// </summary>
        /// <param name="what">
        /// What was reached, in plain words.
        /// </param>
        public SoundBlaster20NotModeledException(string what)
            : base("Sound Blaster 2.0: not modeled yet: " + what)
        {
        }
    }
}
