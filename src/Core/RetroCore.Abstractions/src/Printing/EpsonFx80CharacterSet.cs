//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Source: Epson, "FX-80 Printer User's Manual" (David A. Kater, 1983, part P8294014-0). Page
// numbers are the manual's own printed page numbers (PDF page = manual page + 31):
//  - p.72-74: (ESC)"R" picks one of nine countries; 12 codes (35, 36, 64, 91-94, 96, 123-126)
//    then print international characters stored at ROM locations 0-31 (roman) and 128-159
//    (italic). Table 6-2 and 6-3 show the characters.
//  - p.208, Table 17-1: the ROM location each of those codes points to, per country.
//  - p.241, Appendix A part II: the character at each ROM location 0-31 and 128-159.
//  - p.26 and p.33: codes 32-126 are the roman set, 160-254 the italic version of it.
//  - p.249-253, Appendix C: the width of every ROM character in Proportional Mode, in units of
//    one of the 12 columns of a character (half a dot, 1/120 inch in Pica).

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// The countries of the Epson FX-80 international character sets, numbered as
    /// (ESC)"R" numbers them (FX-80 manual p.72).
    /// </summary>
    public enum EpsonFx80Country
    {
        /// <summary>
        /// USA (ASCII), set 0.
        /// </summary>
        Usa = 0,

        /// <summary>
        /// France, set 1.
        /// </summary>
        France = 1,

        /// <summary>
        /// Germany, set 2.
        /// </summary>
        Germany = 2,

        /// <summary>
        /// England, set 3.
        /// </summary>
        England = 3,

        /// <summary>
        /// Denmark, set 4.
        /// </summary>
        Denmark = 4,

        /// <summary>
        /// Sweden, set 5.
        /// </summary>
        Sweden = 5,

        /// <summary>
        /// Italy, set 6.
        /// </summary>
        Italy = 6,

        /// <summary>
        /// Spain, set 7.
        /// </summary>
        Spain = 7,

        /// <summary>
        /// Japan, set 8 (only through (ESC)"R", there is no switch setting for it, p.74).
        /// </summary>
        Japan = 8,
    }

    /// <summary>
    /// The Epson FX-80 character tables: which ROM location a code prints, the character at each
    /// location, and the Proportional Mode width of each location.
    /// </summary>
    /// <remarks>
    /// <para>A ROM location is 0-255: 0-31 the roman international characters, 32-126 the roman
    /// ASCII characters, 127 the slashed zero, 128-159 the italic international characters,
    /// 160-254 the italic ASCII characters, 255 the italic slashed zero (Appendix A p.237-241,
    /// Appendix C p.250-253).</para>
    /// <para>The characters are for the stand-in font only: the FX-80 dot font ROM has not been
    /// found dumped, so text is drawn in Courier (see <see cref="EpsonFx80Printer"/>).</para>
    /// </remarks>
    public static class EpsonFx80CharacterSet
    {
        // ── Constants ──

        /// <summary>
        /// The ROM location of the slashed zero (Appendix C p.251 lists it at 127, its italic at
        /// 255); switch 1-2 prints it for the digit zero (Appendix K p.296).
        /// </summary>
        public const int SlashedZeroLocation = 127;

        // The 12 codes an international set changes, in the column order of Table 17-1 (p.208).
        private static readonly byte[] s_internationalCodes = { 35, 36, 64, 91, 92, 93, 94, 96, 123, 124, 125, 126 };

        // Table 17-1 (p.208): per country, the ROM location each of the 12 codes points to; 255
        // means the code keeps its ASCII character. Checked against Table 6-2 (p.73).
        private static readonly byte[][] s_internationalLocations =
        {
            //           35   36   64   91   92   93   94   96  123  124  125  126
            new byte[] { 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255 }, // USA
            new byte[] { 255, 255,   0,   5,  15,  16, 255, 255,  30,   2,   1,  22 }, // France
            new byte[] { 255, 255,  16,  23,  24,  25, 255, 255,  26,  27,  28,  17 }, // Germany
            new byte[] {   6, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255 }, // England
            new byte[] { 255, 255, 255,  18,  20,  13, 255, 255,  19,  21,  14, 255 }, // Denmark
            new byte[] { 255,  11,  29,  23,  24,  13,  25,  30,  26,  27,  14,  28 }, // Sweden
            new byte[] { 255, 255, 255,   5, 255,  30, 255,   2,   0,   3,   1,   4 }, // Italy
            new byte[] {  12, 255, 255,   7,   9,   8, 255, 255,  22,  10, 255, 255 }, // Spain
            new byte[] { 255, 255, 255, 255,  31, 255, 255, 255, 255, 255, 255, 255 }, // Japan
        };

        // Appendix A part II (p.241): the characters at ROM locations 0-31 (and, in italic, 128-159).
        // Location 11 is the currency sign, 12 the peseta sign, 22 the umlaut on its own, 29 the
        // capital E acute (the Swedish code 64, Table 6-2).
        private static readonly char[] s_internationalGlyphs =
        {
            'à', 'è', 'ù', 'ò', 'ì', '°', '£', '¡', //  0- 7 a` e` u` o` i` degree pound inverted-!
            '¿', 'Ñ', 'ñ', '¤', '₧', 'Å', 'å', 'ç', //  8-15 inverted-? N~ n~ currency peseta A-ring a-ring c-cedilla
            '§', 'ß', 'Æ', 'æ', 'Ø', 'ø', '¨', 'Ä', // 16-23 section sharp-s AE ae O-slash o-slash umlaut A-umlaut
            'Ö', 'Ü', 'ä', 'ö', 'ü', 'É', 'é', '¥', // 24-31 O-umlaut U-umlaut a-umlaut o-umlaut u-umlaut E-acute e-acute yen
        };

        // Appendix C (p.250-253): the Proportional Mode width of each ROM location 0-255, in
        // twelfths of a Pica character (1/120 inch). Read from the page images, not the text layer.
        private static readonly byte[] s_proportionalWidths =
        {
            12, 12, 11, 10,  6,  8, 12,  5, 12, 12, 11, 12, 12, 12, 12, 11, //   0- 15
            10, 11, 12, 12, 12, 12,  8, 12, 12, 12, 12, 10, 11, 12, 12, 12, //  16- 31
            12,  5,  8, 12, 12, 12, 12,  5,  6,  6, 12, 12,  7, 12,  6, 10, //  32- 47
            12,  8, 12, 12, 12, 12, 12, 12, 12, 12,  6,  6, 10, 12, 10, 12, //  48- 63
            12, 12, 12, 12, 12, 12, 12, 12, 12,  8, 11, 12, 12, 12, 12, 12, //  64- 79
            12, 12, 12, 12, 12, 12, 12, 12, 10, 12, 10,  8, 10,  8, 12, 12, //  80- 95
             5, 12, 11, 11, 11, 12, 10, 11, 11,  8,  9, 10,  8, 12, 11, 12, //  96-111
            11, 11, 11, 12, 11, 12, 12, 12, 10, 12, 10,  9,  5,  9, 12, 12, // 112-127
            11, 11, 11, 11,  8,  8, 12, 10, 11, 12, 12, 12, 12, 12, 11, 11, // 128-143
            12, 11, 12, 12, 12, 11,  9, 12, 12, 12, 11, 11, 12, 12, 11, 12, // 144-159
            12, 10, 10, 12, 11, 12, 12,  5,  8,  8, 12, 12,  8, 12,  7, 10, // 160-175
            12,  9, 12, 12, 12, 12, 11, 12, 12, 11,  8,  9, 10, 11,  9, 11, // 176-191
            12, 12, 12, 12, 12, 12, 12, 12, 12, 10, 12, 12, 10, 12, 12, 12, // 192-207
            12, 12, 12, 12, 12, 12, 11, 12, 12, 12, 12, 11,  7, 11, 10, 12, // 208-223
             5, 11, 11, 11, 12, 11, 12, 11, 11,  9, 10, 11,  9, 11, 10, 11, // 224-239
            11, 11, 10, 11, 10, 11, 10, 12, 12, 11, 12, 10,  9, 10, 12, 12, // 240-255
        };

        // ── Public methods ──

        /// <summary>
        /// Gets the ROM location an ASCII code (32-126) prints in a country's character set.
        /// </summary>
        /// <param name="code">
        /// The code, 32 to 126.
        /// </param>
        /// <param name="country">
        /// The active international set.
        /// </param>
        /// <returns>
        /// The roman ROM location: the code itself, or 0-31 for a code the country changes.
        /// </returns>
        public static int RomanLocation(int code, EpsonFx80Country country)
        {
            int set = (int)country;
            if (set < 0 || set >= s_internationalLocations.Length)
            {
                return code;
            }
            for (int i = 0; i < s_internationalCodes.Length; i++)
            {
                if (s_internationalCodes[i] == code)
                {
                    byte location = s_internationalLocations[set][i];
                    return location == 255 ? code : location;
                }
            }
            return code;
        }

        /// <summary>
        /// Gets the character a ROM location shows, for the stand-in font.
        /// </summary>
        /// <param name="location">
        /// The ROM location, 0 to 255; 128 and up is the italic version of the location 128 lower.
        /// </param>
        /// <returns>
        /// The character.
        /// </returns>
        public static char Glyph(int location)
        {
            int roman = location & 0x7F;
            if (roman < 32)
            {
                return s_internationalGlyphs[roman];
            }
            if (roman == SlashedZeroLocation)
            {
                return 'Ø';
            }
            return (char)roman;
        }

        /// <summary>
        /// Gets whether a ROM location is in the italic half of the ROM.
        /// </summary>
        /// <param name="location">
        /// The ROM location, 0 to 255.
        /// </param>
        /// <returns>
        /// True for 128 to 255.
        /// </returns>
        public static bool IsItalic(int location)
        {
            return location >= 128;
        }

        /// <summary>
        /// Gets the Proportional Mode width of a ROM character (Appendix C p.249-253).
        /// </summary>
        /// <param name="location">
        /// The ROM location, 0 to 255.
        /// </param>
        /// <returns>
        /// The width in twelfths of a Pica character, 1/120 inch each.
        /// </returns>
        public static int ProportionalWidth(int location)
        {
            return s_proportionalWidths[location & 0xFF];
        }
    }
}
