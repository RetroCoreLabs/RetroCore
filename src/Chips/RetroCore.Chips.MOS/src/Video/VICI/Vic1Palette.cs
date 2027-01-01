//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// The VIC-I (VIC-20) 16-colour palette as packed ARGB pixels.
    /// </summary>
    /// <remarks>
    /// The first 8 entries are the colours available for the border and character
    /// foreground; all 16 are available for the background and auxiliary colour.
    /// RGB values follow the commonly-cited VIC-20 palette (c64-wiki). The ordering
    /// differs from the VIC-II palette.
    /// </remarks>
    public static class Vic1Palette
    {
        /// <summary>
        /// The 16 VIC-20 colours as packed ARGB <c>0xAARRGGBB</c> pixels.
        /// </summary>
        public static readonly uint[] Colors =
        {
            0xFF000000, // 0  black
            0xFFFFFFFF, // 1  white
            0xFF782922, // 2  red
            0xFF87D6DD, // 3  cyan
            0xFFAA5FB6, // 4  purple
            0xFF55A049, // 5  green
            0xFF40318D, // 6  blue
            0xFFBFCE72, // 7  yellow
            0xFFAA7449, // 8  orange
            0xFFEAB489, // 9  light orange
            0xFFB86962, // 10 light red
            0xFFC7FFFF, // 11 light cyan
            0xFFEA9FF6, // 12 light purple
            0xFF94E089, // 13 light green
            0xFF8071CC, // 14 light blue
            0xFFFFFFB2, // 15 light yellow
        };
    }
}
