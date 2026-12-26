//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// The card code: which holes in a card column stand for which EBCDIC byte, and the turn
    /// between a card held as 80 EBCDIC bytes (data mode 1) and the same card held as a
    /// 160-byte card image (data mode 2).
    /// </summary>
    /// <remarks>
    /// <para>The table is copied from the "Card Code EBCDIC" column of the CODE TRANSLATION TABLE,
    /// IBM System/370 Reference Summary GX20-1850-3 (November 1976), panels 9, 10, 11 and 12
    /// (bitsavers <c>pdf/ibm/370/referenceCard/GX20-1850-3_System370_Reference_Summary_Nov76.pdf</c>,
    /// PDF pages 9-12, read from the page images). One string per code, X'00' first, written as
    /// on the card; X'40' is "no punches".</para>
    /// <para>GA24-3312-9 (2821 Control Unit) page 9: "The only restriction placed on hole
    /// patterns in any card column is that no more than one punch may occur in rows 1 through 7
    /// ... All other punch combinations are valid (Figure 4)". Zones 12, 11, 0 (8 ways) times
    /// rows 1-7 (none or one: 8 ways) times row 8 times row 9 is 256 patterns, so the 256 codes
    /// and the valid patterns map one to one; any other pattern is an invalid card code (a data
    /// check, GA24-3312-9 page 22 bit 4; GA21-9124-5 page 93 sense byte 0 bit 4).</para>
    /// <para>Holes are a 12-bit number: row 12 = bit 11 (0x800), row 11 = 0x400, row 0 = 0x200,
    /// rows 1 to 9 = 0x100 down to 0x001. The card image layout (GA21-9124-5 page 8, "Card Image
    /// Coding"): the odd byte holds rows 12, 11, 0, 1, 2, 3 in bits 2-7, the even byte rows 4-9
    /// in bits 2-7, bits 0 and 1 zero. That is the high and the low six bits of the 12-bit
    /// number.</para>
    /// </remarks>
    public static class S370CardCode
    {
        /// <summary>
        /// The card code of every EBCDIC byte, X'00' to X'FF', exactly as printed in GX20-1850-3
        /// panels 9-12. An empty string is "no punches" (X'40').
        /// </summary>
        private static readonly string[] CardCodeText =
        {
            // Panel 9: X'00'-X'3F'.
            "12-0-1-8-9", "12-1-9", "12-2-9", "12-3-9", "12-4-9", "12-5-9", "12-6-9", "12-7-9",
            "12-8-9", "12-1-8-9", "12-2-8-9", "12-3-8-9", "12-4-8-9", "12-5-8-9", "12-6-8-9", "12-7-8-9",
            "12-11-1-8-9", "11-1-9", "11-2-9", "11-3-9", "11-4-9", "11-5-9", "11-6-9", "11-7-9",
            "11-8-9", "11-1-8-9", "11-2-8-9", "11-3-8-9", "11-4-8-9", "11-5-8-9", "11-6-8-9", "11-7-8-9",
            "11-0-1-8-9", "0-1-9", "0-2-9", "0-3-9", "0-4-9", "0-5-9", "0-6-9", "0-7-9",
            "0-8-9", "0-1-8-9", "0-2-8-9", "0-3-8-9", "0-4-8-9", "0-5-8-9", "0-6-8-9", "0-7-8-9",
            "12-11-0-1-8-9", "1-9", "2-9", "3-9", "4-9", "5-9", "6-9", "7-9",
            "8-9", "1-8-9", "2-8-9", "3-8-9", "4-8-9", "5-8-9", "6-8-9", "7-8-9",

            // Panel 10: X'40'-X'7F'.
            string.Empty, "12-0-1-9", "12-0-2-9", "12-0-3-9", "12-0-4-9", "12-0-5-9", "12-0-6-9", "12-0-7-9",
            "12-0-8-9", "12-1-8", "12-2-8", "12-3-8", "12-4-8", "12-5-8", "12-6-8", "12-7-8",
            "12", "12-11-1-9", "12-11-2-9", "12-11-3-9", "12-11-4-9", "12-11-5-9", "12-11-6-9", "12-11-7-9",
            "12-11-8-9", "11-1-8", "11-2-8", "11-3-8", "11-4-8", "11-5-8", "11-6-8", "11-7-8",
            "11", "0-1", "11-0-2-9", "11-0-3-9", "11-0-4-9", "11-0-5-9", "11-0-6-9", "11-0-7-9",
            "11-0-8-9", "0-1-8", "12-11", "0-3-8", "0-4-8", "0-5-8", "0-6-8", "0-7-8",
            "12-11-0", "12-11-0-1-9", "12-11-0-2-9", "12-11-0-3-9", "12-11-0-4-9", "12-11-0-5-9", "12-11-0-6-9", "12-11-0-7-9",
            "12-11-0-8-9", "1-8", "2-8", "3-8", "4-8", "5-8", "6-8", "7-8",

            // Panel 11: X'80'-X'BF'.
            "12-0-1-8", "12-0-1", "12-0-2", "12-0-3", "12-0-4", "12-0-5", "12-0-6", "12-0-7",
            "12-0-8", "12-0-9", "12-0-2-8", "12-0-3-8", "12-0-4-8", "12-0-5-8", "12-0-6-8", "12-0-7-8",
            "12-11-1-8", "12-11-1", "12-11-2", "12-11-3", "12-11-4", "12-11-5", "12-11-6", "12-11-7",
            "12-11-8", "12-11-9", "12-11-2-8", "12-11-3-8", "12-11-4-8", "12-11-5-8", "12-11-6-8", "12-11-7-8",
            "11-0-1-8", "11-0-1", "11-0-2", "11-0-3", "11-0-4", "11-0-5", "11-0-6", "11-0-7",
            "11-0-8", "11-0-9", "11-0-2-8", "11-0-3-8", "11-0-4-8", "11-0-5-8", "11-0-6-8", "11-0-7-8",
            "12-11-0-1-8", "12-11-0-1", "12-11-0-2", "12-11-0-3", "12-11-0-4", "12-11-0-5", "12-11-0-6", "12-11-0-7",
            "12-11-0-8", "12-11-0-9", "12-11-0-2-8", "12-11-0-3-8", "12-11-0-4-8", "12-11-0-5-8", "12-11-0-6-8", "12-11-0-7-8",

            // Panel 12: X'C0'-X'FF'.
            "12-0", "12-1", "12-2", "12-3", "12-4", "12-5", "12-6", "12-7",
            "12-8", "12-9", "12-0-2-8-9", "12-0-3-8-9", "12-0-4-8-9", "12-0-5-8-9", "12-0-6-8-9", "12-0-7-8-9",
            "11-0", "11-1", "11-2", "11-3", "11-4", "11-5", "11-6", "11-7",
            "11-8", "11-9", "12-11-2-8-9", "12-11-3-8-9", "12-11-4-8-9", "12-11-5-8-9", "12-11-6-8-9", "12-11-7-8-9",
            "0-2-8", "11-0-1-9", "0-2", "0-3", "0-4", "0-5", "0-6", "0-7",
            "0-8", "0-9", "11-0-2-8-9", "11-0-3-8-9", "11-0-4-8-9", "11-0-5-8-9", "11-0-6-8-9", "11-0-7-8-9",
            "0", "1", "2", "3", "4", "5", "6", "7",
            "8", "9", "12-11-0-2-8-9", "12-11-0-3-8-9", "12-11-0-4-8-9", "12-11-0-5-8-9", "12-11-0-6-8-9", "12-11-0-7-8-9",
        };

        private static readonly ushort[] HolesOfCode = BuildHoles();
        private static readonly short[] CodeOfHoles = BuildReverse();

        /// <summary>
        /// Value meaning "no EBCDIC code" in the reverse table.
        /// </summary>
        private const short NoCode = -1;

        /// <summary>
        /// The holes for an EBCDIC byte.
        /// </summary>
        /// <param name="ebcdic">
        /// The byte.
        /// </param>
        /// <returns>
        /// The 12-bit hole pattern (row 12 = 0x800 ... row 9 = 0x001).
        /// </returns>
        public static ushort ToHoles(byte ebcdic) => HolesOfCode[ebcdic];

        /// <summary>
        /// The EBCDIC byte for a hole pattern.
        /// </summary>
        /// <param name="holes">
        /// The 12-bit hole pattern.
        /// </param>
        /// <param name="ebcdic">
        /// The byte, when the pattern is valid.
        /// </param>
        /// <returns>
        /// False for an invalid card code (more than one punch in rows 1-7, GA24-3312-9 page 9)
        /// or a number above 12 bits.
        /// </returns>
        public static bool TryFromHoles(int holes, out byte ebcdic)
        {
            ebcdic = 0;
            if ((uint)holes > 0xFFF)
            {
                return false;
            }

            short c = CodeOfHoles[holes];
            if (c == NoCode)
            {
                return false;
            }

            ebcdic = (byte)c;
            return true;
        }

        /// <summary>
        /// The card code as printed in GX20-1850-3, for messages and tests.
        /// </summary>
        /// <param name="ebcdic">
        /// The byte.
        /// </param>
        /// <returns>
        /// For example "12-0-1-8-9"; "no punches" for X'40'.
        /// </returns>
        public static string CardCodeName(byte ebcdic) => CardCodeText[ebcdic].Length == 0 ? "no punches" : CardCodeText[ebcdic];

        /// <summary>
        /// Turn an 80-byte EBCDIC card into a 160-byte card image (GA21-9124-5 page 8).
        /// </summary>
        /// <param name="card">
        /// 80 EBCDIC bytes.
        /// </param>
        /// <returns>
        /// 160 bytes, two a column.
        /// </returns>
        public static byte[] ToCardImage(byte[] card)
        {
            ArgumentNullException.ThrowIfNull(card);
            if (card.Length != S370CardDeck.Columns)
            {
                throw new ArgumentException("A card has 80 columns, this one " + card.Length + ".", nameof(card));
            }

            byte[] image = new byte[S370CardDeck.CardImageBytes];
            for (int col = 0; col < S370CardDeck.Columns; col++)
            {
                ushort holes = HolesOfCode[card[col]];
                image[2 * col] = (byte)((holes >> 6) & 0x3F);
                image[(2 * col) + 1] = (byte)(holes & 0x3F);
            }

            return image;
        }

        /// <summary>
        /// Turn a 160-byte card image into 80 EBCDIC bytes.
        /// </summary>
        /// <param name="image">
        /// 160 bytes, two a column; bits 0 and 1 of each byte are not looked at (ignored for
        /// punching, zero for reading, GA21-9124-5 page 8).
        /// </param>
        /// <param name="card">
        /// The 80 EBCDIC bytes. CHOSEN: X'00' for a column with an invalid card code (GA24-3312-9
        /// page 22 and GA21-9124-5 page 93 give the data check, not the byte sent).
        /// </param>
        /// <param name="badColumn">
        /// The first column (1-80) with an invalid card code, or 0 when all are valid.
        /// </param>
        /// <returns>
        /// True when every column is a valid card code.
        /// </returns>
        public static bool TryFromCardImage(byte[] image, out byte[] card, out int badColumn)
        {
            ArgumentNullException.ThrowIfNull(image);
            if (image.Length != S370CardDeck.CardImageBytes)
            {
                throw new ArgumentException("A card image has 160 bytes, this one " + image.Length + ".", nameof(image));
            }

            card = new byte[S370CardDeck.Columns];
            badColumn = 0;
            for (int col = 0; col < S370CardDeck.Columns; col++)
            {
                int holes = ((image[2 * col] & 0x3F) << 6) | (image[(2 * col) + 1] & 0x3F);
                if (!TryFromHoles(holes, out byte e))
                {
                    if (badColumn == 0) badColumn = col + 1;
                    continue;
                }

                card[col] = e;
            }

            return badColumn == 0;
        }

        /// <summary>
        /// Parse the printed table into hole patterns.
        /// </summary>
        /// <returns>
        /// 256 patterns.
        /// </returns>
        private static ushort[] BuildHoles()
        {
            var holes = new ushort[256];
            for (int code = 0; code < 256; code++)
            {
                holes[code] = Parse(CardCodeText[code]);
            }

            return holes;
        }

        /// <summary>
        /// Build the pattern-to-code table. Fails at start-up when two codes share a pattern,
        /// which would mean a copying error in the table.
        /// </summary>
        /// <returns>
        /// 4096 entries, <see cref="NoCode"/> where the pattern is not a card code.
        /// </returns>
        private static short[] BuildReverse()
        {
            var reverse = new short[4096];
            for (int i = 0; i < reverse.Length; i++)
            {
                reverse[i] = NoCode;
            }

            for (int code = 0; code < 256; code++)
            {
                ushort h = HolesOfCode[code];
                if (reverse[h] != NoCode)
                {
                    throw new InvalidOperationException("Card code table: X'" + code.ToString("X2") + "' and X'" + reverse[h].ToString("X2") + "' have the same holes.");
                }

                reverse[h] = (short)code;
            }

            return reverse;
        }

        /// <summary>
        /// Parse "12-0-1-8-9" into holes.
        /// </summary>
        /// <param name="text">
        /// Rows joined with '-'; empty for no punches.
        /// </param>
        /// <returns>
        /// The 12-bit pattern.
        /// </returns>
        private static ushort Parse(string text)
        {
            int holes = 0;
            int i = 0;
            while (i < text.Length)
            {
                int row = 0;
                while (i < text.Length && text[i] != '-')
                {
                    row = (row * 10) + (text[i] - '0');
                    i++;
                }

                i++;
                int bit = row switch
                {
                    12 => 0x800,
                    11 => 0x400,
                    0 => 0x200,
                    >= 1 and <= 9 => 0x200 >> row,
                    _ => throw new InvalidOperationException("Card code table: bad row " + row + " in '" + text + "'."),
                };
                holes |= bit;
            }

            return (ushort)holes;
        }
    }
}
