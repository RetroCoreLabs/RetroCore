//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

// Source: HP, "LaserJet series II Printer Technical Reference Manual", part 33440-90905, First
// Edition May 1987 (bitsavers scan of the August 1989 printing). Pages are the manual's own:
//  - Table A-3 (p.A-3 to A-9): the Roman-8 set, one description per code; 0-127 is ASCII, 128-159
//    are "undefined control code", 160 and 255 "undefined".
//  - Table 8-2 (p.8-8): the ISO sets the printer makes from Roman-8 by changing 12 codes (35, 36,
//    64, 91-94, 96, 123-126). Where the scan shows a small raised accent that differs from the
//    ASCII row (the tilde, umlaut, acute and overline at 126, 123 and 64), it is written as that
//    accent; at 94 and 96 the scan shows the same ^ and ` as the ASCII row, so they stay ASCII.
//  - Table 8-5 (p.8-18): the internal fonts carry Roman-8, IBM-US (PC-8), IBM-DN (PC-8 DIN) and
//    ECMA-94, and these ISO sets: 2, 4, 6, 10, 11, 14, 15, 16, 17, 21, 25, 57, 60, 61, 69, 84,
//    85, HP Spanish and HP German.
//  - p.10-6: a symbol set's number is (value field x 32) + (termination letter) - 64.
//  - Table 10-1 (p.10-5): which codes a font of each type prints.
// ECMA-94 (ISO 100, Latin 1) has no table in the manual; it is the Latin alphabet No. 1 of the
// ECMA-94 standard (the same characters as ISO 8859-1), which the manual names. IBM-US is drawn
// only in Figure 7-3 (p.7-3), where its codes 32-126 are the ASCII characters; the rest of it and
// all of IBM-DN have no table in the manual.

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// What looking up a character code in a symbol set found.
    /// </summary>
    public enum LaserJet2CharacterLookup
    {
        /// <summary>
        /// The set has a character at the code.
        /// </summary>
        Defined,

        /// <summary>
        /// The code is in the printable range but the set has no character there; the printer
        /// moves on as for a space (p.13-5).
        /// </summary>
        Undefined,

        /// <summary>
        /// The manual has no table for this code in this set.
        /// </summary>
        NoTable,
    }

    /// <summary>
    /// The HP LaserJet II symbol sets: their numbers and their characters.
    /// </summary>
    /// <remarks>
    /// A symbol set number is the value of the font descriptor's symbol set field (p.10-6):
    /// <c>ESC ( 8U</c> is 8 x 32 + 'U' - 64 = 277.
    /// </remarks>
    public static class LaserJet2SymbolSets
    {
        // ── Fields ──

        // Roman-8 codes 160 to 255 from Table A-3 (p.A-7 to A-9); a NUL is "undefined".
        private static readonly string s_roman8High =
            "\0" + "ÀÂÈÊËÎÏ" + "´" + "`" + "ˆ" + "¨" + "˜" + "ÙÛ" + "₤" +
            "‾" + "Ýý°Çç" + "Ññ¡¿¤£¥§" + "ƒ" + "¢" +
            "âêôûáéóúàèòùäëöü" +
            "ÅîØÆåíøæÄìÖÜÉïßÔ" +
            "ÁÃã" + "Đđ" + "ÍÌÓÒÕõŠšÚŸÿ" +
            "Þþ" + "·" + "µ¶¾" + "―" + "¼½ªº«" + "■" + "»±" + "\0";

        // The ISO and HP national sets of Table 8-2: the set number, then the characters at codes
        // 35, 36, 64, 91, 92, 93, 94, 96, 123, 124, 125 and 126.
        private static readonly int[] s_isoSets =
        {
            Ascii, Iso2Irv, Iso4UnitedKingdom, Iso25French, Iso69French, HpGerman, Iso21German,
            Iso15Italian, Iso14JisAscii, Iso57Chinese, Iso10Swedish, Iso11Swedish, HpSpanish,
            Iso17Spanish, Iso85SpanishIbm, Iso16Portuguese, Iso84Portuguese, Iso60Norwegian1,
            Iso61Norwegian2,
        };

        private static readonly string[] s_isoCharacters =
        {
            "#$@[\\]^`{|}~",
            "#¤@[\\]^`{|}‾",
            "£$@[\\]^`{|}‾",
            "£$à°ç§^`éùè¨",
            "£$à°ç§^µéùè¨",
            "£$§ÄÖÜ^`äöüß",
            "#$§ÄÖÜ^`äöüß",
            "£$§°çé^ùàòèì",
            "#$@[¥]^`{|}‾",
            "#¥@[\\]^`{|}‾",
            "#¤@ÄÖÅ^`äöå‾",
            "#¤ÉÄÖÅÜéäöåü",
            "#$@¡Ñ¿°`{ñ}˜",
            "£$§¡Ñ¿^`°ñç˜",
            "#$·¡ÑÇ¿`´ñç¨",
            "#$§ÃÇÕ^`ãçõ°",
            "#$´ÃÇÕ^`ãçõ˜",
            "#$@ÆØÅ^`æøå‾",
            "§$@ÆØÅ^`æøå|",
        };

        // The 12 codes Table 8-2 changes.
        private static readonly int[] s_isoCodes = { 35, 36, 64, 91, 92, 93, 94, 96, 123, 124, 125, 126 };

        // ── Constants ──

        /// <summary>HP Roman-8, <c>ESC ( 8U</c> (Table 8-1 p.8-7).</summary>
        public const int Roman8 = (8 * 32) + 'U' - 64;

        /// <summary>ISO 6 ASCII, <c>ESC ( 0U</c>.</summary>
        public const int Ascii = 'U' - 64;

        /// <summary>ISO 2 International Reference Version, <c>ESC ( 2U</c>.</summary>
        public const int Iso2Irv = (2 * 32) + 'U' - 64;

        /// <summary>ISO 4 United Kingdom, <c>ESC ( 1E</c>.</summary>
        public const int Iso4UnitedKingdom = 32 + 'E' - 64;

        /// <summary>ISO 25 French, <c>ESC ( 0F</c>.</summary>
        public const int Iso25French = 'F' - 64;

        /// <summary>ISO 69 French, <c>ESC ( 1F</c>.</summary>
        public const int Iso69French = 32 + 'F' - 64;

        /// <summary>HP German, <c>ESC ( 0G</c>.</summary>
        public const int HpGerman = 'G' - 64;

        /// <summary>ISO 21 German, <c>ESC ( 1G</c>.</summary>
        public const int Iso21German = 32 + 'G' - 64;

        /// <summary>ISO 15 Italian, <c>ESC ( 0I</c>.</summary>
        public const int Iso15Italian = 'I' - 64;

        /// <summary>ISO 14 JIS ASCII, <c>ESC ( 0K</c>.</summary>
        public const int Iso14JisAscii = 'K' - 64;

        /// <summary>ISO 57 Chinese, <c>ESC ( 2K</c>.</summary>
        public const int Iso57Chinese = (2 * 32) + 'K' - 64;

        /// <summary>ISO 10 Swedish, <c>ESC ( 3S</c>.</summary>
        public const int Iso10Swedish = (3 * 32) + 'S' - 64;

        /// <summary>ISO 11 Swedish, <c>ESC ( 0S</c>.</summary>
        public const int Iso11Swedish = 'S' - 64;

        /// <summary>HP Spanish, <c>ESC ( 1S</c>.</summary>
        public const int HpSpanish = 32 + 'S' - 64;

        /// <summary>ISO 17 Spanish, <c>ESC ( 2S</c>.</summary>
        public const int Iso17Spanish = (2 * 32) + 'S' - 64;

        /// <summary>ISO 85 Spanish (IBM), <c>ESC ( 6S</c>.</summary>
        public const int Iso85SpanishIbm = (6 * 32) + 'S' - 64;

        /// <summary>ISO 16 Portuguese, <c>ESC ( 4S</c>.</summary>
        public const int Iso16Portuguese = (4 * 32) + 'S' - 64;

        /// <summary>ISO 84 Portuguese, <c>ESC ( 5S</c>.</summary>
        public const int Iso84Portuguese = (5 * 32) + 'S' - 64;

        /// <summary>ISO 60 Norwegian version 1, <c>ESC ( 0D</c>.</summary>
        public const int Iso60Norwegian1 = 'D' - 64;

        /// <summary>ISO 61 Norwegian version 2, <c>ESC ( 1D</c>.</summary>
        public const int Iso61Norwegian2 = 32 + 'D' - 64;

        /// <summary>IBM-US (PC-8), <c>ESC ( 10U</c>.</summary>
        public const int Pc8 = (10 * 32) + 'U' - 64;

        /// <summary>IBM-DN (PC-8 Danish/Norwegian), <c>ESC ( 11U</c>.</summary>
        public const int Pc8Dn = (11 * 32) + 'U' - 64;

        /// <summary>ISO 100 ECMA-94 (Latin 1), <c>ESC ( 0N</c>.</summary>
        public const int Ecma94 = 'N' - 64;

        // ── Public methods ──

        /// <summary>
        /// Gets the symbol set number of a symbol set command (p.10-6).
        /// </summary>
        /// <param name="value">
        /// The command's value field.
        /// </param>
        /// <param name="termination">
        /// The command's termination letter.
        /// </param>
        /// <returns>
        /// The number.
        /// </returns>
        public static int FromCommand(int value, char termination)
        {
            return (value * 32) + termination - 64;
        }

        /// <summary>
        /// Gets the name of a symbol set as a command writes it, for example <c>8U</c>.
        /// </summary>
        /// <param name="set">
        /// The symbol set number.
        /// </param>
        /// <returns>
        /// The name.
        /// </returns>
        public static string Name(int set)
        {
            return (set / 32).ToString(System.Globalization.CultureInfo.InvariantCulture) + (char)((set % 32) + 64);
        }

        /// <summary>
        /// Gets whether the LaserJet II's internal fonts carry a symbol set (Table 8-5 p.8-18).
        /// </summary>
        /// <param name="set">
        /// The symbol set number.
        /// </param>
        /// <returns>
        /// True when the internal fonts have it.
        /// </returns>
        public static bool IsInternal(int set)
        {
            if (set == Roman8 || set == Pc8 || set == Pc8Dn || set == Ecma94)
            {
                return true;
            }
            return IsoIndex(set) >= 0;
        }

        /// <summary>
        /// Gets the font type (Table 10-1 p.10-5) of an internal font in a symbol set: 7-bit for
        /// the ISO sets, 8-bit for Roman-8 and ECMA-94, PC-8 for the two IBM sets.
        /// </summary>
        /// <param name="set">
        /// An internal symbol set.
        /// </param>
        /// <returns>
        /// 0, 1 or 2.
        /// </returns>
        /// <remarks>
        /// The manual says only that a font's type "should be set appropriately for the font's
        /// symbol set" (p.10-5); the type of each internal font is read from its set that way.
        /// </remarks>
        public static int InternalFontType(int set)
        {
            if (set == Pc8 || set == Pc8Dn)
            {
                return 2;
            }
            return set == Roman8 || set == Ecma94 ? 1 : 0;
        }

        /// <summary>
        /// Gets whether a font of a type prints a code as a character (Table 10-1 p.10-5).
        /// </summary>
        /// <param name="fontType">
        /// The font type: 0 7-bit, 1 8-bit, 2 PC-8.
        /// </param>
        /// <param name="code">
        /// The character code.
        /// </param>
        /// <returns>
        /// True when the code is in the font's printable range.
        /// </returns>
        public static bool IsPrintable(int fontType, int code)
        {
            switch (fontType)
            {
                case 0:
                    return code >= 32 && code <= 127;
                case 1:
                    return (code >= 32 && code <= 127) || (code >= 160 && code <= 255);
                default:
                    return code != 0 && (code < 7 || code > 15) && code != 27;
            }
        }

        /// <summary>
        /// Looks up the character a code prints in a symbol set.
        /// </summary>
        /// <param name="set">
        /// The symbol set number.
        /// </param>
        /// <param name="code">
        /// The character code, 0 to 255.
        /// </param>
        /// <param name="character">
        /// The character, when one is defined.
        /// </param>
        /// <returns>
        /// Whether the set has a character there, has none, or has no table in the manual.
        /// </returns>
        public static LaserJet2CharacterLookup Lookup(int set, int code, out char character)
        {
            character = '\0';
            if (set == Pc8)
            {
                // Figure 7-3 (p.7-3) shows codes 32-126 as ASCII; nothing else is tabled.
                if (code >= 32 && code <= 126)
                {
                    character = (char)code;
                    return LaserJet2CharacterLookup.Defined;
                }
                return LaserJet2CharacterLookup.NoTable;
            }
            if (set == Pc8Dn)
            {
                return LaserJet2CharacterLookup.NoTable;
            }
            if (set == Ecma94)
            {
                // The ECMA-94 Latin alphabet No. 1: ASCII, then 160-255 as in ISO 8859-1.
                if ((code >= 32 && code <= 126) || (code >= 160 && code <= 255))
                {
                    character = (char)code;
                    return LaserJet2CharacterLookup.Defined;
                }
                return LaserJet2CharacterLookup.Undefined;
            }
            if (code >= 32 && code <= 126)
            {
                character = (char)code;
                int iso = IsoIndex(set);
                if (iso >= 0)
                {
                    for (int i = 0; i < s_isoCodes.Length; i++)
                    {
                        if (s_isoCodes[i] == code)
                        {
                            character = s_isoCharacters[iso][i];
                            break;
                        }
                    }
                }
                return LaserJet2CharacterLookup.Defined;
            }
            if (set == Roman8 && code >= 160)
            {
                character = s_roman8High[code - 160];
                return character == '\0' ? LaserJet2CharacterLookup.Undefined : LaserJet2CharacterLookup.Defined;
            }
            if (set == Roman8 || IsoIndex(set) >= 0)
            {
                // 127 (Roman-8 "Delete") and 160 / 255 have no character.
                return LaserJet2CharacterLookup.Undefined;
            }
            return LaserJet2CharacterLookup.NoTable;
        }

        // ── Private methods ──

        // The row of Table 8-2 for a set, or -1.
        private static int IsoIndex(int set)
        {
            return Array.IndexOf(s_isoSets, set);
        }
    }
}
