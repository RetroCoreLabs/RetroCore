//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// What the chip reads in the second half of a clock, the half that belongs to the processor unless the chip takes
    /// it ([B] 3.6.2, 3.6.3).
    /// </summary>
    public enum Vic2SecondHalf : byte
    {
        /// <summary>
        /// Nothing: the processor has the bus.
        /// </summary>
        Processor,

        /// <summary>
        /// c-access: the character pointer and the colour of one column, on a bad line only.
        /// </summary>
        CharacterPointer,

        /// <summary>
        /// The first of the three s-accesses of a sprite, if its DMA is on.
        /// </summary>
        SpriteByte1,

        /// <summary>
        /// The third of the three s-accesses of a sprite, if its DMA is on.
        /// </summary>
        SpriteByte3,
    }
}
