//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>Number base a memory dump is shown in.</summary>
    public enum NumberBase
    {
        /// <summary>Base 16.</summary>
        Hex,

        /// <summary>Base 8, the Norsk Data habit.</summary>
        Octal,

        /// <summary>Base 10.</summary>
        Decimal,
    }

    /// <summary>
    /// Formats the numbers in a memory dump so columns line up: a value of a given bit width,
    /// zero-padded to the digits that base needs for that width. Shared by every front end that
    /// shows memory, so a 16-bit word reads the same in the Avalonia debugger and in the Cli.
    /// </summary>
    public static class MemoryDumpFormatter
    {
        /// <summary>
        /// The base a CPU declares in its description: "Octal" and "Decimal" are honoured, anything
        /// else (including nothing) is hex.
        /// </summary>
        /// <param name="declaredPresentation">The CPU description's presentation text, or null.</param>
        /// <returns>The base.</returns>
        public static NumberBase FromDeclaredPresentation(string? declaredPresentation)
        {
            if (string.Equals(declaredPresentation, "Octal", StringComparison.OrdinalIgnoreCase)) return NumberBase.Octal;
            if (string.Equals(declaredPresentation, "Decimal", StringComparison.OrdinalIgnoreCase)) return NumberBase.Decimal;
            return NumberBase.Hex;
        }

        /// <summary>How many digits a base needs for a value of <paramref name="bits"/> bits.</summary>
        /// <param name="bits">Width in bits, 1..64.</param>
        /// <param name="numberBase">The base.</param>
        /// <returns>Digit count.</returns>
        public static int DigitsFor(int bits, NumberBase numberBase)
        {
            if (bits < 1) bits = 1;
            if (bits > 64) bits = 64;
            switch (numberBase)
            {
                case NumberBase.Octal:
                    return (bits + 2) / 3;
                case NumberBase.Decimal:
                    {
                        ulong max = bits >= 64 ? ulong.MaxValue : (1UL << bits) - 1;
                        return max.ToString(CultureInfo.InvariantCulture).Length;
                    }
                default:
                    return (bits + 3) / 4;
            }
        }

        /// <summary>Format a value, zero-padded to <see cref="DigitsFor"/>.</summary>
        /// <param name="value">The value.</param>
        /// <param name="bits">Its width in bits.</param>
        /// <param name="numberBase">The base.</param>
        /// <returns>The text, no prefix.</returns>
        public static string FormatUnit(ulong value, int bits, NumberBase numberBase)
        {
            int digits = DigitsFor(bits, numberBase);
            switch (numberBase)
            {
                case NumberBase.Octal:
                    return Convert.ToString((long)value, 8).PadLeft(digits, '0');
                case NumberBase.Decimal:
                    return value.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
                default:
                    return value.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Join consecutive bytes into one unit in a CPU's byte order.
        /// </summary>
        /// <param name="bytes">The bytes, lowest address first.</param>
        /// <param name="bigEndian">True when the first byte is the most significant.</param>
        /// <returns>The unit value.</returns>
        public static ulong JoinBytes(ReadOnlySpan<byte> bytes, bool bigEndian)
        {
            ulong unit = 0;
            for (int k = 0; k < bytes.Length; k++)
            {
                if (bigEndian) unit = (unit << 8) | bytes[k];
                else unit |= (ulong)bytes[k] << (8 * k);
            }

            return unit;
        }
    }
}
