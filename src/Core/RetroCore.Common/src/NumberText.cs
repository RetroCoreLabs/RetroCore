//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Common
{
    /// <summary>The three ways a debugger shows a whole number.</summary>
    public enum NumberBase
    {
        /// <summary>Sixteen-based, with <c>0x</c> in front.</summary>
        Hex = 16,

        /// <summary>Ten-based, with no mark.</summary>
        Decimal = 10,

        /// <summary>Eight-based, with a <c>B</c> at the end.</summary>
        Octal = 8,
    }

    /// <summary>
    /// Reads and writes whole numbers the way a debugger's user types and sees them.
    /// </summary>
    /// <remarks>
    /// <para>The marks: <c>0x1F</c> is sixteen-based, <c>1234B</c> is eight-based, <c>D124</c> is
    /// ten-based, and a number with no mark is ten-based. A zero in front (<c>0377</c>) makes a number
    /// eight-based only on a machine whose own tools count in eights, such as the ND-100; the caller
    /// says whether it is one. nd100x's debugger reads the same forms.</para>
    /// <para>What <see cref="Format"/> writes, <see cref="TryParse"/> reads back as the same number.</para>
    /// </remarks>
    public static class NumberText
    {
        /// <summary>Reads a number.</summary>
        /// <param name="text">The text; spaces around it do not matter.</param>
        /// <param name="leadingZeroIsOctal">True on a machine that counts in eights.</param>
        /// <param name="value">Receives the number.</param>
        /// <returns><see langword="false"/> when the text is not a number, or does not fit in 64 bits.</returns>
        public static bool TryParse(ReadOnlySpan<char> text, bool leadingZeroIsOctal, out ulong value)
        {
            text = text.Trim();
            value = 0;
            if (text.Length == 0) return false;

            // 0x first: in 0x1B the B is a digit, not the mark for eight-based.
            if (text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
            {
                return ulong.TryParse(text.Slice(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
            }

            char last = text[text.Length - 1];
            if (last == 'B' || last == 'b')
            {
                return TryParseOctal(text.Slice(0, text.Length - 1), out value);
            }

            if (text[0] == 'D' || text[0] == 'd')
            {
                return ulong.TryParse(text.Slice(1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
            }

            if (leadingZeroIsOctal && text.Length > 1 && text[0] == '0')
            {
                return TryParseOctal(text.Slice(1), out value);
            }

            return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Writes a number.</summary>
        /// <param name="value">The number.</param>
        /// <param name="shown">The way to show it.</param>
        /// <param name="bits">
        /// How many bits the value has, or 0 when that is not known. An eight-based number is filled
        /// with zeros to that width, as the ND-100 prints it: six digits for a word.
        /// </param>
        /// <returns>The text, with its mark.</returns>
        public static string Format(ulong value, NumberBase shown, int bits = 0)
        {
            switch (shown)
            {
                case NumberBase.Decimal:
                    return value.ToString(CultureInfo.InvariantCulture);

                case NumberBase.Octal:
                    // 64 bits are 22 eight-based digits.
                    Span<char> digits = stackalloc char[23];
                    digits[22] = 'B';
                    int at = 22;
                    int wanted = Math.Clamp((bits + 2) / 3, 1, 22);
                    while (value != 0 || 22 - at < wanted)
                    {
                        digits[--at] = (char)('0' + (int)(value & 7));
                        value >>= 3;
                    }
                    return new string(digits.Slice(at));

                default:
                    return "0x" + value.ToString("X", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Reads the name of a way to show numbers: <c>octal</c>, <c>decimal</c> or <c>hex</c>.</summary>
        /// <param name="word">The word, in capital or small letters.</param>
        /// <param name="shown">Receives the way.</param>
        /// <returns><see langword="false"/> for another word.</returns>
        public static bool TryParseBaseName(string? word, out NumberBase shown)
        {
            shown = NumberBase.Hex;
            if (string.Equals(word, "hex", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(word, "octal", StringComparison.OrdinalIgnoreCase)) { shown = NumberBase.Octal; return true; }
            if (string.Equals(word, "decimal", StringComparison.OrdinalIgnoreCase)) { shown = NumberBase.Decimal; return true; }
            return false;
        }

        private static bool TryParseOctal(ReadOnlySpan<char> digits, out ulong value)
        {
            value = 0;
            if (digits.Length == 0) return false;
            for (int i = 0; i < digits.Length; i++)
            {
                char c = digits[i];
                // Three more bits must fit.
                if (c < '0' || c > '7' || (value >> 61) != 0)
                {
                    value = 0;
                    return false;
                }
                value = (value << 3) | (uint)(c - '0');
            }
            return true;
        }
    }
}
