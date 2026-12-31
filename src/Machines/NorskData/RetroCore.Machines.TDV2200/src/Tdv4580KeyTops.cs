//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The keys of a real 4580 keyboard with layout 965313: where each one sits, how large it is, what
    /// is printed on it and which colour it has.
    /// </summary>
    /// <remarks>
    /// Read from a photograph of a Norwegian ND 246 keyboard, which has the key names of this layout.
    /// Widths were measured on it with one key of the top row, P1 to P8, as the unit. The names in the
    /// layout and the names on the photograph are the same. The shades are those of RetroTerm's drawing of
    /// this keyboard: a photograph shows which keys share a colour, but not the exact shade.
    /// </remarks>
    internal static class Tdv4580KeyTops
    {
        // The main block ends at the same right edge in every row.
        private const double MainWidth = 15.46;
        private const double EditingColumn = 15.96;
        private const double KeypadColumn = 19.96;

        // Five positions of the ROM's table that are not on the photographed keyboard but send a code:
        // beside the keypad, so that they can still be pressed.
        private const double UnprintedColumn = 24.46;

        private const double CapsWidth = 1.46;
        private const double LockWidth = 1.26;
        private const double ShiftWidth = 1.73;
        private const double LastOfRowCWidth = 1.2;

        // Square, round top and line around the top.
        private static readonly string[] s_white = { "#EBEBE1", "#F5F5F0", "#C3C3BE" };
        private static readonly string[] s_orange = { "#D2A046", "#E6C378", "#B48C3C" };
        private static readonly string[] s_brown = { "#8C5F37", "#AA8255", "#78502D" };

        private const string OrangeKeys = " G0 G9 G10 G11 G12 G13 G47 G48 G49 G51 G52 G53 G54 F47 F48 F49 F51 F52 F53 F54"
            + " E13 E14 E47 E48 E49 E51 E52 E53 E54 D99 D13 D48 C99 C13 ";
        private const string BrownKeys = " G1 G2 G3 G4 G5 G6 G7 G8 G14 D47 D49 C47 C48 C49 B47 B48 B49 A47 A48 A49 ";

        // Position and print; a line break where the key has two lines. Both Shift keys and the space
        // bar are blank.
        private static readonly string[] s_print =
        {
            "G0", "ESC", "G1", "P1", "G2", "P2", "G3", "P3", "G4", "P4", "G5", "P5", "G6", "P6", "G7", "P7", "G8", "P8",
            "G9", "MERK", "G10", "FELT", "G11", "AVSN", "G12", "SETN", "G13", "ORD", "G14", "LOKAL",
            "G47", "STRYK", "G48", "KOPI", "G49", "FLYTT", "G51", "FUNK", "G52", "SKRIV", "G53", "HJELP", "G54", "SLUTT",
            "F47", "\u2013\nTAB\n+", "F48", "...)\n(...", "F49", "aaa\na\u0332a\u0332a\u0332", "F51", "F1", "F52", "F2", "F53", "F3", "F54", "F4",
            "E0", "CAPS", "E1", "!\n1", "E2", "\"\n2", "E3", "#\n3", "E4", "$\n4", "E5", "%\n5", "E6", "&\n6", "E7", "/\n7",
            "E8", "(\n8", "E9", ")\n9", "E10", "=\n0", "E11", "?\n+", "E12", "`\n@", "E13", "\u2B91", "E14", "\u2C65",
            "E47", ">>\n<<", "E48", "JUST", "E49", "><\n<>", "E51", "F5", "E52", "F6", "E53", "F7", "E54", "F8",
            "D99", "INNS\nEKSP", "D0", "CTRL", "D1", "Q", "D2", "W", "D3", "E", "D4", "R", "D5", "T", "D6", "Y", "D7", "U",
            "D8", "I", "D9", "O", "D10", "P", "D11", "\u00C5", "D12", "~\n^", "D13", "\u21DF",
            "D47", "\u21E6\n\u21E7", "D48", "ANGRE", "D49", "\u21E8\n\u21E9", "D51", "7", "D52", "8", "D53", "9", "D54", "\u23B5",
            "C99", "\u3030", "C0", "LOCK", "C1", "A", "C2", "S", "C3", "D", "C4", "F", "C5", "G", "C6", "H", "C7", "J", "C8", "K",
            "C9", "L", "C10", "\u00D8", "C11", "\u00C6", "C12", "*\n'", "C13", "\u21B5",
            "C47", "\u21E6", "C48", "\u2191", "C49", "\u21E8", "C51", "4", "C52", "5", "C53", "6", "C54", "-",
            "B0", ">\n<", "B1", "Z", "B2", "X", "B3", "C", "B4", "V", "B5", "B", "B6", "N", "B7", "M", "B8", ";\n,", "B9", ":\n.", "B10", "_\n-",
            "B47", "\u2190", "B48", "\u2196", "B49", "\u2192", "B51", "1", "B52", "2", "B53", "3", "B54", "E\nN\nT\nE\nR",
            "A47", "\u21E4", "A48", "\u2193", "A49", "\u21E5", "A51", "0", "A53", ".",
        };

        /// <summary>
        /// Finds what is printed on a key.
        /// </summary>
        /// <param name="position">
        /// The key position, such as C1.
        /// </param>
        /// <returns>
        /// The print, or null for a blank key and for a position that is not on the photographed keyboard.
        /// </returns>
        public static string? PrintOn(string position)
        {
            for (int i = 0; i < s_print.Length; i += 2)
            {
                if (s_print[i] == position) return s_print[i + 1];
            }
            return null;
        }

        /// <summary>
        /// Finds a key's colours.
        /// </summary>
        /// <param name="position">
        /// The key position.
        /// </param>
        /// <param name="shape">
        /// The round top with its colours, or null for a position that is not on the photographed keyboard.
        /// </param>
        /// <returns>
        /// The colour around the round top as #RRGGBB, or null.
        /// </returns>
        public static string? ColourOf(string position, out KeyShape? shape)
        {
            shape = null;
            if (!IsOnThePhotograph(position)) return null;
            string word = " " + position + " ";
            string[] colours = OrangeKeys.Contains(word, StringComparison.Ordinal) ? s_orange
                : BrownKeys.Contains(word, StringComparison.Ordinal) ? s_brown : s_white;
            shape = new KeyShape(topColor: colours[1], topEdgeColor: colours[2]);
            return colours[0];
        }

        /// <summary>
        /// Finds where a key sits and how large it is, in key units.
        /// </summary>
        /// <param name="position">
        /// The key position, such as C1 or A53.
        /// </param>
        /// <param name="row">
        /// The row, 0 for G down to 6 for A.
        /// </param>
        /// <param name="column">
        /// The left edge.
        /// </param>
        /// <param name="width">
        /// The width.
        /// </param>
        /// <param name="height">
        /// The height: 2 for Return and ENTER, else 1.
        /// </param>
        /// <returns>
        /// False for a name that is not a key position.
        /// </returns>
        public static bool TryPlace(string position, out double row, out double column, out double width, out double height)
        {
            column = 0;
            width = 1;
            height = position == "C13" || position == "B54" ? 2 : 1;
            row = position.Length < 2 ? -1 : "GFEDCBA".IndexOf(position[0], StringComparison.Ordinal);
            if (row < 0 || !int.TryParse(position.AsSpan(1), out int number)) return false;

            if (number == 50)
            {
                column = UnprintedColumn;
            }
            else if (number > 50 && number <= 54)
            {
                column = KeypadColumn + (number - 51);
                if (position == "A51") width = 2;
            }
            else if (number >= 47 && number <= 49)
            {
                column = EditingColumn + (number - 47);
            }
            else if (number == 99 || (number >= 0 && number <= 14))
            {
                PlaceInMainBlock(position[0], number, out column, out width);
            }
            else
            {
                return false;
            }
            return true;
        }

        private static bool IsOnThePhotograph(string position) =>
            PrintOn(position) != null || position == "A5" || position == "B99" || position == "B11";

        private static void PlaceInMainBlock(char row, int number, out double column, out double width)
        {
            width = 1;
            column = 0;
            switch (row)
            {
                case 'E':
                    if (number == 0) width = CapsWidth;
                    else column = CapsWidth + number - 1;
                    break;
                case 'D':
                    // Position 99 comes first in this row and the next, then 0.
                    if (number != 99) column = number + 1;
                    if (number == 13) width = MainWidth - column;
                    break;
                case 'C':
                    if (number == 0)
                    {
                        column = 1;
                        width = LockWidth;
                    }
                    else if (number == 13)
                    {
                        column = MainWidth - 1;
                    }
                    else if (number != 99)
                    {
                        column = LockWidth + number;
                        if (number == 12) width = LastOfRowCWidth;
                    }
                    break;
                case 'B':
                    if (number == 99) width = ShiftWidth;
                    else column = ShiftWidth + number;
                    if (number == 11) width = ShiftWidth;
                    break;
                case 'A':
                    // The space bar, from the left edge of X to the right edge of the key with the colon.
                    column = ShiftWidth + 2;
                    width = 8;
                    break;
                default:
                    column = number;
                    if (number == 14) width = MainWidth - column;
                    break;
            }
        }
    }
}
