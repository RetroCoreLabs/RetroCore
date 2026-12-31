// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Globalization;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The packed decimal format of the 68881 and 68882: three long words with one decimal digit in every four bits.
    /// </summary>
    /// <remarks>
    /// <para>Figure 3-11 of the MC68881/MC68882 User's Manual
    /// (https://www.nxp.com/docs/en/reference-manual/MC68881UM.pdf):</para>
    ///  - first long: bit 31 sign, bit 30 sign of the exponent, bits 29 and 28 set for infinity and NaN only, bits 27 to
    ///    16 the exponent in three digits, bits 3 to 0 the digit before the decimal point.
    ///  - second and third long: the 16 digits behind the point.
    /// </remarks>
    internal static class PackedDecimal
    {
        /// <summary>
        /// The most digits there are.
        /// </summary>
        internal const int MaxDigits = 17;

        private const uint Negative = 0x8000_0000;
        private const uint NegativeExponent = 0x4000_0000;
        private const uint Special = 0x7FFF_0000;
        private const uint ExponentMask = 0x0FFF_0000;

        // d.ddddddddddddddddE-ddd and a sign; both directions go through this text, because the library rounds it right.
        private const int TextLength = 28;

        /// <summary>
        /// Makes a number of the three long words.
        /// </summary>
        /// <param name="first">
        /// The long word with the signs, the exponent and the first digit.
        /// </param>
        /// <param name="second">
        /// The first eight digits behind the point.
        /// </param>
        /// <param name="third">
        /// The last eight digits.
        /// </param>
        /// <returns>
        /// The number.
        /// </returns>
        internal static double Read(uint first, uint second, uint third)
        {
            bool isNegative = (first & Negative) != 0;
            if ((first & ExponentMask) == ExponentMask)
            {
                if ((second | third) != 0) return double.NaN;
                return isNegative ? double.NegativeInfinity : double.PositiveInfinity;
            }

            Span<char> text = stackalloc char[TextLength];
            int n = 0;
            text[n++] = isNegative ? '-' : '+';
            text[n++] = Digit(first, 0);
            text[n++] = '.';
            for (int i = 7; i >= 0; i--) text[n++] = Digit(second, i);
            for (int i = 7; i >= 0; i--) text[n++] = Digit(third, i);
            text[n++] = 'E';
            text[n++] = (first & NegativeExponent) != 0 ? '-' : '+';
            for (int i = 6; i >= 4; i--) text[n++] = Digit(first, i);
            return double.Parse(text.Slice(0, n), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Makes the three long words of a number.
        /// </summary>
        /// <param name="value">
        /// The number.
        /// </param>
        /// <param name="kFactor">
        /// 1 to 17: that many digits. 0 and below: that many digits behind the decimal point of the number written without
        /// an exponent.
        /// </param>
        /// <param name="first">
        /// The long word with the signs, the exponent and the first digit.
        /// </param>
        /// <param name="second">
        /// The first eight digits behind the point.
        /// </param>
        /// <param name="third">
        /// The last eight digits.
        /// </param>
        internal static void Write(double value, int kFactor, out uint first, out uint second, out uint third)
        {
            first = double.IsNegative(value) ? Negative : 0;
            second = 0;
            third = 0;
            if (double.IsNaN(value))
            {
                // A NaN the chip makes itself has all bits set.
                first = Special;
                second = 0xFFFF_FFFF;
                third = 0xFFFF_FFFF;
                return;
            }
            if (double.IsInfinity(value))
            {
                first |= Special;
                return;
            }
            if (value == 0) return;

            Span<char> text = stackalloc char[TextLength];
            value = Math.Abs(value);
            int digits = kFactor;
            if (kFactor <= 0) digits = Format(value, MaxDigits, text) + 1 - kFactor;
            digits = Math.Clamp(digits, 1, MaxDigits);
            int exponent = Format(value, digits, text);

            first |= (uint)(text[0] - '0');
            // The digits behind the point start at 2: "d.ddd".
            for (int i = 1; i < digits; i++)
            {
                uint digit = (uint)(text[i + 1] - '0');
                if (i <= 8) second |= digit << ((8 - i) * 4);
                else third |= digit << ((16 - i) * 4);
            }

            if (exponent < 0) first |= NegativeExponent;
            uint size = (uint)Math.Abs(exponent);
            first |= ((size / 100) << 24) | ((size / 10 % 10) << 20) | ((size % 10) << 16);
        }

        // Writes "d.dddE+ddd" with that many digits and gives the exponent.
        private static int Format(double value, int digits, Span<char> text)
        {
            Span<char> format = stackalloc char[3];
            format[0] = 'E';
            format[1] = (char)('0' + ((digits - 1) / 10));
            format[2] = (char)('0' + ((digits - 1) % 10));
            value.TryFormat(text, out int length, format, CultureInfo.InvariantCulture);
            return int.Parse(text.Slice(length - 4, 4), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        // The chip does not look for digits above 9; the manual calls the result useless. Here they count as 9.
        private static char Digit(uint word, int place) => (char)('0' + Math.Min((word >> (place * 4)) & 0xF, 9));
    }
}
