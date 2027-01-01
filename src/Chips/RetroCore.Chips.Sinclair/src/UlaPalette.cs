//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// The 16-colour ZX Spectrum palette as ARGB (0xAARRGGBB) values.
    /// </summary>
    /// <remarks>
    /// The Spectrum encodes colour as 3 bits in GRB order — bit 0 = BLUE,
    /// bit 1 = RED, bit 2 = GREEN — so indices 0..7 are:
    /// black, blue, red, magenta, green, cyan, yellow, white.
    ///
    /// Two intensity levels selected by the attribute BRIGHT bit (bit 6):
    ///  - Normal (BRIGHT=0): the lit primaries use 0xCD (205) intensity.
    ///  - Bright  (BRIGHT=1): the lit primaries use 0xFF (255) intensity.
    ///
    /// Black is identical at both intensities (there is no "bright black").
    /// The two levels 0xCD and 0xFF are a choice of this emulator; no document gives them.
    /// </remarks>
    public static class UlaPalette
    {
        /// <summary>
        /// Number of entries in the full palette (8 normal + 8 bright).
        /// </summary>
        public const int ColourCount = 16;

        // Index layout: [bright*8 + colour], colour bits are (G R B).
        private static readonly uint[] s_colours =
        {
            // ── Normal (BRIGHT = 0), lit channels at 0xCD ──
            0xFF000000, // 0 black
            0xFF0000CD, // 1 blue
            0xFFCD0000, // 2 red
            0xFFCD00CD, // 3 magenta
            0xFF00CD00, // 4 green
            0xFF00CDCD, // 5 cyan
            0xFFCDCD00, // 6 yellow
            0xFFCDCDCD, // 7 white

            // ── Bright (BRIGHT = 1), lit channels at 0xFF ──
            0xFF000000, // 8  black (same as normal black)
            0xFF0000FF, // 9  blue
            0xFFFF0000, // 10 red
            0xFFFF00FF, // 11 magenta
            0xFF00FF00, // 12 green
            0xFF00FFFF, // 13 cyan
            0xFFFFFF00, // 14 yellow
            0xFFFFFFFF  // 15 white
        };

        /// <summary>
        /// ARGB colour for a 3-bit Spectrum colour value at the given brightness.
        /// </summary>
        /// <param name="colour">
        /// 3-bit colour value (0..7), GRB order.
        /// </param>
        /// <param name="bright">
        /// true for the BRIGHT intensity level.
        /// </param>
        /// <returns>
        /// Packed 0xAARRGGBB colour.
        /// </returns>
        public static uint Argb(int colour, bool bright)
        {
            int index = (bright ? 8 : 0) + (colour & 0x07);
            return s_colours[index];
        }

        /// <summary>
        /// ARGB colour by absolute palette index (0..15). Index 0..7 = normal,
        /// 8..15 = bright.
        /// </summary>
        /// <param name="index">
        /// Palette index; only its lowest 4 bits count.
        /// </param>
        /// <returns>
        /// Packed 0xAARRGGBB colour.
        /// </returns>
        public static uint ArgbByIndex(int index) => s_colours[index & 0x0F];
    }
}
