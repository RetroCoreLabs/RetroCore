//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>The two line codes of the IBM 2741 that the TK5 system uses.</summary>
    public enum Ibm2741CodeKind
    {
        /// <summary>Correspondence code: the standard Selectric print element (GA24-3415-3 Figure 6, page 16).</summary>
        Correspondence,

        /// <summary>PTTC/EBCD code (GA24-3415-3 Figure 10, page 20).</summary>
        Ebcd,
    }

    /// <summary>
    /// The line codes of an IBM 2741 (IBM 2741 Communications Terminal, GA24-3415-3, Figures 6 and
    /// 10, read from the page images). A code is seven bits in the order they go on the line after
    /// the start bit: B, A, 8, 4, 2, 1, C (GA27-2703-2 page 39: "The B bit is the first bit
    /// transmitted after the start bit. An odd-parity (check) bit is transmitted following the 1
    /// bit"); here B is bit 0 and C bit 6.
    /// </summary>
    /// <remarks>
    /// Every code of both charts has odd parity over its seven bits, which the tests check, so a
    /// misread bit in a row would show. The function codes are the same in both charts.
    /// </remarks>
    public sealed class Ibm2741Code
    {
        /// <summary>Bit B, the first after the start bit.</summary>
        public const int B = 0x01;

        /// <summary>Bit A.</summary>
        public const int A = 0x02;

        /// <summary>Bit 8.</summary>
        public const int Eight = 0x04;

        /// <summary>Bit 4.</summary>
        public const int Four = 0x08;

        /// <summary>Bit 2.</summary>
        public const int Two = 0x10;

        /// <summary>Bit 1.</summary>
        public const int One = 0x20;

        /// <summary>Bit C, the check bit, last before the stop bit.</summary>
        public const int C = 0x40;

        /// <summary>Upper case (UC): 8 4 2.</summary>
        public const int UpperCase = Eight | Four | Two;

        /// <summary>Lower case (LC): B A 8 4 2.</summary>
        public const int LowerCase = B | A | Eight | Four | Two;

        /// <summary>End of transmission (EOT, circle C): C 8 4 2 1.</summary>
        public const int EndOfTransmission = C | Eight | Four | Two | One;

        /// <summary>End of address (EOA, circle D): 8 2 1, the same code as a graphic (GA24-3415-3 page 15).</summary>
        public const int EndOfAddress = Eight | Two | One;

        /// <summary>New line (NL, carrier return and line feed): B C 8 4 1.</summary>
        public const int NewLine = B | C | Eight | Four | One;

        /// <summary>Line feed (LF): A C 8 4 1.</summary>
        public const int LineFeed = A | C | Eight | Four | One;

        /// <summary>Horizontal tab (HT): B A 8 4 1.</summary>
        public const int Tab = B | A | Eight | Four | One;

        /// <summary>Backspace (BS): B C 8 4 2.</summary>
        public const int Backspace = B | C | Eight | Four | Two;

        /// <summary>Bypass (BY): A 8 4, starts print inhibit (page 13).</summary>
        public const int Bypass = A | Eight | Four;

        /// <summary>Restore (RES): B 8 4, ends print inhibit (page 13).</summary>
        public const int Restore = B | Eight | Four;

        /// <summary>Idle (IL): B 8 4 2 1.</summary>
        public const int Idle = B | Eight | Four | Two | One;

        /// <summary>Delete (DEL): every bit.</summary>
        public const int Delete = 0x7F;

        /// <summary>End of block (EOB): A C 8 4 2 (GA24-3415-3 Figure 6; A27-3012-0 Figure 2-22 "-A842-C").</summary>
        public const int EndOfBlockCode = A | C | Eight | Four | Two;

        /// <summary>Y, the positive answer as the 2703 knows it: B A 8 2 1 (A27-3012-0 Figure 2-22).</summary>
        public const int Y = B | A | Eight | Two | One;

        /// <summary>N, the negative answer as the 2703 knows it: B (A27-3012-0 Figure 2-22).</summary>
        public const int N = B;

        /// <summary>Space: C.</summary>
        public const int Space = C;

        private static readonly Ibm2741Code CorrespondenceTable = Build(
            // Figure 6, GA24-3415-3 page 16: lower case, upper case, bits.
            ". . BC2~; : BAC41~, , BA421~' \" BC4~! ° B~= + BA2~- _ BA821~/ ? BA8~1 ± 1~2 @ 2~3 # C21~4 $ 8~5 % 4~6 ¢ C42~7 & C41~8 * 421~9 ( 821~0 ) C81"
            + "~a A BC421~b B AC821~c C AC421~d D A41~e E AC4~f F BAC21~g G BA1~h H A81~i I B42~j J BAC~k K A42~l L AC8~m M BC1"
            + "~n N AC2~o O BC8~p P BA4~q Q BAC42~r R B41~s S B81~t T A~u U A21~v V B21~w W BC821~x X AC1~y Y BAC81~z Z C82");

        private static readonly Ibm2741Code EbcdTable = Build(
            // Figure 10, GA24-3415-3 page 20.
            ". ¬ BA821~$ ! BC821~, | AC821~# \" 821~@ ¢ A~& + BAC~- _ B~/ ? AC1~1 = 1~2 < 2~3 ; C21~4 : 4~5 % C41~6 ' C42~7 > 421~8 * 8~9 ( C81~0 ) C82"
            + "~a A BA1~b B BA2~c C BAC21~d D BA4~e E BAC41~f F BAC42~g G BA421~h H BA8~i I BAC81~j J BC1~k K BC2~l L B21~m M BC4"
            + "~n N B41~o O B42~p P BC421~q Q BC8~r R B81~s S AC2~t T A21~u U AC4~v V A41~w W A42~x X AC421~y Y AC8~z Z A81");

        // Graphic of each code, lower and upper case; '\0' for none.
        private readonly char[] _lower = new char[128];
        private readonly char[] _upper = new char[128];

        // Code of each character (0-255 of Latin-1, where the four non-ASCII graphics live), plus 0x80 for upper case; -1 for none.
        private readonly short[] _codeOf = new short[256];

        private Ibm2741Code()
        {
            Array.Fill(_codeOf, (short)-1);
        }

        /// <summary>The table of a code.</summary>
        /// <param name="kind">Which code.</param>
        /// <returns>The table.</returns>
        public static Ibm2741Code For(Ibm2741CodeKind kind) => kind == Ibm2741CodeKind.Ebcd ? EbcdTable : CorrespondenceTable;

        /// <summary>The graphic a code prints.</summary>
        /// <param name="code">The line code.</param>
        /// <param name="upper">Upper case.</param>
        /// <returns>The character, or '\0' for a code that prints nothing.</returns>
        public char Graphic(int code, bool upper) => upper ? _upper[code & 0x7F] : _lower[code & 0x7F];

        /// <summary>The code that types a character.</summary>
        /// <param name="c">The character (Latin-1).</param>
        /// <param name="code">The line code.</param>
        /// <param name="upper">True when it is on the upper case of its key.</param>
        /// <returns>False when the keyboard has no such character.</returns>
        public bool TryCode(char c, out int code, out bool upper)
        {
            code = 0;
            upper = false;
            if (c == ' ')
            {
                code = Space;
                return true;
            }

            if (c > 0xFF || _codeOf[c] < 0) return false;
            code = _codeOf[c] & 0x7F;
            upper = (_codeOf[c] & 0x80) != 0;
            return true;
        }

        /// <summary>Parse "lower upper bits~..." rows (~ is in neither chart); a code or character twice is an error in the table.</summary>
        private static Ibm2741Code Build(string rows)
        {
            Ibm2741Code table = new Ibm2741Code();
            string[] parts = rows.Split('~');
            for (int i = 0; i < parts.Length; i++)
            {
                string row = parts[i];
                char lower = row[0];
                char upper = row[2];
                int code = 0;
                for (int k = 4; k < row.Length; k++)
                {
                    code |= row[k] switch
                    {
                        'B' => B,
                        'A' => A,
                        '8' => Eight,
                        '4' => Four,
                        '2' => Two,
                        '1' => One,
                        'C' => C,
                        _ => throw new InvalidOperationException("2741 table row '" + row + "'"),
                    };
                }

                if (table._lower[code] != '\0') throw new InvalidOperationException("2741 table: code twice in row '" + row + "'");
                table._lower[code] = lower;
                table._upper[code] = upper;
                if (table._codeOf[lower] < 0) table._codeOf[lower] = (short)code;
                if (table._codeOf[upper] < 0) table._codeOf[upper] = (short)(code | 0x80);
            }

            return table;
        }

        /// <summary>Latin-1 bytes of a character for printing as UTF-8.</summary>
        /// <param name="c">The character.</param>
        /// <param name="into">At least two bytes.</param>
        /// <returns>The bytes written.</returns>
        internal static int Utf8(char c, Span<byte> into)
        {
            if (c < 0x80)
            {
                into[0] = (byte)c;
                return 1;
            }

            ReadOnlySpan<char> one = stackalloc char[1] { c };
            return Encoding.UTF8.GetBytes(one, into);
        }
    }
}
