//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VDC
{
    /// <summary>
    /// The 16-entry RGBI palette the VDC drives onto its dedicated RGBI monitor
    /// output, as packed ARGB pixels.
    /// </summary>
    /// <remarks>
    /// The VDC produces a 4-bit digital RGBI signal (the de-facto CGA/EGA 16-colour
    /// palette). The exact VDC colour-code to RGBI bit mapping is to be validated
    /// against the C128 ROM at the C128 machine stage; this table uses the
    /// standard RGBI ordering.
    /// </remarks>
    public static class VdcPalette
    {
        /// <summary>The 16 RGBI colours as packed ARGB <c>0xAARRGGBB</c> pixels.</summary>
        public static readonly uint[] Colors =
        {
            0xFF000000, // 0  black
            0xFF555555, // 1  dark grey
            0xFF0000AA, // 2  blue
            0xFF5555FF, // 3  light blue
            0xFF00AA00, // 4  green
            0xFF55FF55, // 5  light green
            0xFF00AAAA, // 6  cyan
            0xFF55FFFF, // 7  light cyan
            0xFFAA0000, // 8  red
            0xFFFF5555, // 9  light red
            0xFFAA00AA, // 10 magenta
            0xFFFF55FF, // 11 light magenta
            0xFFAA5500, // 12 brown
            0xFFFFFF55, // 13 yellow
            0xFFAAAAAA, // 14 light grey
            0xFFFFFFFF, // 15 white
        };
    }
}
