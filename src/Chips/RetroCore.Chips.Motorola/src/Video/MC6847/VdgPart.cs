//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.Video.MC6847
{
    /// <summary>
    /// Which chip an <see cref="MC6847VDG"/> is.
    /// </summary>
    public enum VdgPart
    {
        /// <summary>
        /// The MC6847: 64 characters, no small letters. GM0 to GM2 do nothing in the text modes. Its INT/EXT pin
        /// is joined to GM0, as on the Dragons and the Color Computers, and picks semigraphics 6.
        /// </summary>
        MC6847,

        /// <summary>
        /// The MC6847T1: 96 characters with small letters. In the text modes GM0 brings in the small letters, GM1
        /// turns every character to its inverse, and GM2 gives the border the colour of the background. It has no
        /// semigraphics 6. Its INT/EXT pin is low: the characters inside the chip.
        /// </summary>
        /// <remarks>
        /// Source: Motorola MC6847T1 data sheet, ADI-1048, 1985, pages 13 to 17.
        /// </remarks>
        MC6847T1,
    }
}
