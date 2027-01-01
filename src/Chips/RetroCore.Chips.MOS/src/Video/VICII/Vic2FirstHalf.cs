//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// What the chip reads in the first half of a clock, the half in which it always has the bus ([B] 3.6.2, 3.6.3).
    /// </summary>
    public enum Vic2FirstHalf : byte
    {
        /// <summary>
        /// Idle access: a read at $3FFF that nobody needs.
        /// </summary>
        Idle,

        /// <summary>
        /// r-access: one row of the dynamic RAM is refreshed.
        /// </summary>
        Refresh,

        /// <summary>
        /// g-access: the graphics of one column, from the character set or the bitmap.
        /// </summary>
        Graphics,

        /// <summary>
        /// p-access: the pointer to the data of a sprite.
        /// </summary>
        SpritePointer,

        /// <summary>
        /// The second of the three s-accesses of a sprite. An idle access when the DMA of the sprite is off.
        /// </summary>
        SpriteByte2,
    }
}
