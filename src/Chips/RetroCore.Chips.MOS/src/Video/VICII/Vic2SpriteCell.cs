//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// What a sprite shows in one cell.
    /// </summary>
    internal struct Vic2SpriteCell
    {
        /// <summary>
        /// The dots that are not transparent.
        /// </summary>
        internal ulong Dots;

        /// <summary>
        /// The code of the colour of each of these dots, 0 elsewhere.
        /// </summary>
        internal ulong Codes;

        /// <summary>
        /// The dots at which the sprite stands behind the foreground.
        /// </summary>
        internal ulong Behind;
    }
}
