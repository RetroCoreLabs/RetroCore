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
    /// <para>The marks: <c>0x1F</c> is sixteen-based, <c>1234B</c> is eight-based, <c>124D</c> and
    /// <c>D124</c> are ten-based, and a number with no mark is ten-based. A zero in front (<c>0377</c>) makes a number
    /// eight-based, on every machine (Ronny, 2026-12-29).</para>
    /// <para>At the RetroCore prompt a number with no mark follows the <c>radix</c> command instead:
    /// <see cref="TryParseTyped"/>.</para>
    /// <para>What <see cref="Format"/> writes, <see cref="TryParse"/> reads back as the same number.</para>
    /// </remarks>
    public static class NumberText
    {
        /// <summary>Reads a number.</summary>
        /// <param name="text">The text; spaces around it do not matter.</param>
        /// <param name="value">Receives the number.</param>
        /// <returns><see langword="false"/> when the text is not a number, or does not fit in 64 bits.</returns>
        public static bool TryParse(ReadOnlySpan<char> text, out ulong value)
        {
            text = text.Trim();
            value = 0;
            if (text.Length == 0) return false;

            // 0x first: in 0x1B and 0x1D the last character is a digit, not a mark.
            if (text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
            {
                return ulong.TryParse(text.Slice(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
            }

            char last = text[text.Length - 1];
            if (last == 'B' || last == 'b')
            {
                return TryParseOctal(text.Slice(0, text.Length - 1), out value);
            }

            if (last == 'D' || last == 'd')
            {
                return ulong.TryParse(text.Slice(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
            }

            if (text[0] == 'D' || text[0] == 'd')
            {
                return ulong.TryParse(text.Slice(1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
            }

            if (text.Length > 1 && text[0] == '0')
            {
                return TryParseOctal(text.Slice(1), out value);
            }

            return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// Reads a number typed at the prompt. A number with no mark is read in the base set with the
        /// <c>radix</c> command (<see cref="Numeric.currentNumericPresentation"/>).
        /// </summary>
        /// <remarks>
        /// The marks win over the base: <c>0x1F</c> and <c>$1F</c> sixteen-based; <c>0377</c>,
        /// <c>0o377</c> and <c>o377</c> eight-based; <c>d124</c> ten-based; <c>0b101</c> two-based.
        /// <c>1234B</c>, <c>124D</c> and <c>D124</c> are marks only where a number with no mark is not
        /// sixteen-based, because B and D are digits there.
        /// </remarks>
        /// <param name="text">The text; spaces around it do not matter.</param>
        /// <param name="value">Receives the number.</param>
        /// <returns><see langword="false"/> when the text is not a number, or does not fit in 64 bits.</returns>
        public static bool TryParseTyped(string? text, out ulong value)
        {
            value = 0;
            ReadOnlySpan<char> typed = text.AsSpan().Trim();
            if (typed.Length == 0) return false;

            if (typed[0] == '$') return TryParseHex(typed.Slice(1), out value);
            if (typed[0] == 'o') return TryParseOctal(typed.Slice(1), out value);
            if (typed[0] == 'd') return ulong.TryParse(typed.Slice(1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
            if (typed.Length > 2 && typed[0] == '0')
            {
                char mark = typed[1];
                if (mark == 'o' || mark == 'O') return TryParseOctal(typed.Slice(2), out value);
                if (mark == 'b' || mark == 'B') return ulong.TryParse(typed.Slice(2), NumberStyles.AllowBinarySpecifier, CultureInfo.InvariantCulture, out value);
            }

            bool marked = typed[0] == '0';
            Numeric.NumericPresentation bare = Numeric.currentNumericPresentation;
            if (bare == Numeric.NumericPresentation.Hex || bare == Numeric.NumericPresentation.CmbHex)
            {
                if (!marked) return TryParseHex(typed, out value);

                // B is a digit in this base, so 01B is a mistake and not 1.
                if (typed.Length > 1 && typed[1] != 'x' && typed[1] != 'X') return TryParseOctal(typed, out value);
            }

            char last = typed[typed.Length - 1];
            bool hasMarkAtEnd = last == 'B' || last == 'b' || last == 'D' || last == 'd';
            if (!marked && bare == Numeric.NumericPresentation.Octal && typed[0] != 'D' && !hasMarkAtEnd)
            {
                return TryParseOctal(typed, out value);
            }

            return TryParse(typed, out value);
        }

        private static bool TryParseHex(ReadOnlySpan<char> digits, out ulong value)
        {
            return ulong.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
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
