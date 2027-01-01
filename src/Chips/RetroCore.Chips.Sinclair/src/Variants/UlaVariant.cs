//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// Which ULA: the two families have lines and frames of different lengths.
    /// </summary>
    /// <remarks>
    /// The numbers are in <see cref="UlaTiming"/>, with their sources. The gate array of the +2A and +3 is a different
    /// chip and is not one of these.
    /// </remarks>
    public enum UlaVariant
    {
        /// <summary>
        /// The ULA of the 48K: 312 lines of 224 T-states, 50.08 frames in a second at 3.5 MHz.
        /// </summary>
        Ula48K,

        /// <summary>
        /// The ULA of the 128K: 311 lines of 228 T-states, 50.02 frames in a second at 3.5469 MHz.
        /// </summary>
        Ula128K
    }
}
