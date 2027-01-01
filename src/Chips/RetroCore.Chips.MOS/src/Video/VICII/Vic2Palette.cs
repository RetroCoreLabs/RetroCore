//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The sixteen colours of the chip as screen colours.
    /// </summary>
    /// <remarks>
    /// The chip makes no red, green and blue but a brightness and an angle on the colour circle. The values here are
    /// those of Philip Timmermann, "Calculating the color palette of the VIC II", version 1, February 2017,
    /// https://www.pepto.de/projects/colorvic/: his nine levels of brightness and his standard setting of the monitor
    /// (brightness 50, contrast 100, saturation 50).
    /// </remarks>
    public static class Vic2Palette
    {
        /// <summary>
        /// The colours by number, 0xAARRGGBB.
        /// </summary>
        public static readonly uint[] Colors =
        {
            0xFF000000, // 0 black
            0xFFFFFFFF, // 1 white
            0xFF813338, // 2 red
            0xFF75CEC8, // 3 cyan
            0xFF8E3C97, // 4 purple
            0xFF56AC4D, // 5 green
            0xFF2E2C9B, // 6 blue
            0xFFEDF171, // 7 yellow
            0xFF8E5029, // 8 orange
            0xFF553800, // 9 brown
            0xFFC46C71, // 10 light red
            0xFF4A4A4A, // 11 dark grey
            0xFF7B7B7B, // 12 medium grey
            0xFFA9FF9F, // 13 light green
            0xFF706DEB, // 14 light blue
            0xFFB2B2B2, // 15 light grey
        };
    }
}
