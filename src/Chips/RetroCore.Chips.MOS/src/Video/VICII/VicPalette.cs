//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The 16-entry VIC-II colour palette as packed ARGB pixels, shared by every
    /// VIC-II variant and rendering unit.
    /// </summary>
    /// <remarks>
    /// RGB values follow Philip Timmermann's measured "Pepto" palette
    /// (https://www.pepto.de/projects/colorvic/). Indices match the C64 colour
    /// numbers 0-15 (black, white, red, cyan, ...). The graphics and sprite
    /// sequencers index this table directly, so it lives in one place instead of
    /// on the chip class (where the legacy code held it as
    /// <c>MOS6569._m6569_colors</c>).
    /// </remarks>
    public static class VicPalette
    {
        /// <summary>
        /// Source palette entries (preserved as <see cref="ColorMap"/> for
        /// readability); <see cref="Colors"/> is the packed form used on hot paths.
        /// </summary>
        public static readonly ColorMap[] Entries =
        {
            new ColorMap(0x00, 0x00, 0x00),  // 0  black
            new ColorMap(0xff, 0xff, 0xff),  // 1  white
            new ColorMap(0x81, 0x33, 0x38),  // 2  red
            new ColorMap(0x75, 0xce, 0xc8),  // 3  cyan
            new ColorMap(0x8e, 0x3c, 0x97),  // 4  purple
            new ColorMap(0x56, 0xac, 0x4d),  // 5  green
            new ColorMap(0x2e, 0x2c, 0x9b),  // 6  blue
            new ColorMap(0xed, 0xf1, 0x71),  // 7  yellow
            new ColorMap(0x8e, 0x50, 0x29),  // 8  orange
            new ColorMap(0x55, 0x38, 0x00),  // 9  brown
            new ColorMap(0xc4, 0x6c, 0x71),  // 10 light red
            new ColorMap(0x4a, 0x4a, 0x4a),  // 11 dark grey
            new ColorMap(0x7b, 0x7b, 0x7b),  // 12 grey
            new ColorMap(0xa9, 0xff, 0x9f),  // 13 light green
            new ColorMap(0x70, 0x6d, 0xeb),  // 14 light blue
            new ColorMap(0xb2, 0xb2, 0xb2),  // 15 light grey
        };

        /// <summary>
        /// The palette pre-packed into ARGB <c>0xAARRGGBB</c> pixels. Indexed by
        /// the 4-bit C64 colour number on every pixel decode.
        /// </summary>
        public static readonly uint[] Colors = BuildColors();

        private static uint[] BuildColors()
        {
            uint[] packed = new uint[Entries.Length];
            for (int i = 0; i < Entries.Length; i++)
            {
                packed[i] = Entries[i];
            }
            return packed;
        }
    }
}
