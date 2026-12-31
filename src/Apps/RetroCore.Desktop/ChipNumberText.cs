//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Addresses, offsets, values and masks of the chip windows as text: hexadecimal, or octal on a machine whose
    /// processor says its numbers are octal.
    /// </summary>
    internal static class ChipNumberText
    {
        /// <summary>
        /// A number with its prefix, padded to the digits its width needs.
        /// </summary>
        /// <param name="value">
        /// The number.
        /// </param>
        /// <param name="bits">
        /// Its width in bits.
        /// </param>
        /// <param name="octal">
        /// True for octal.
        /// </param>
        /// <returns>
        /// For example 0x1F or 0o037.
        /// </returns>
        public static string Format(ulong value, int bits, bool octal)
        {
            return octal
                ? "0o" + MemoryDumpFormatter.FormatUnit(value, bits, NumberBase.Octal)
                : "0x" + MemoryDumpFormatter.FormatUnit(value, bits, NumberBase.Hex);
        }

        /// <summary>
        /// The mask of a field, with no more digits than it needs.
        /// </summary>
        /// <param name="mask">
        /// The mask.
        /// </param>
        /// <param name="octal">
        /// True for octal.
        /// </param>
        /// <returns>
        /// For example 0x70 or 0o160.
        /// </returns>
        public static string FormatMask(ulong mask, bool octal)
        {
            return octal ? Format(mask, 1, true) : "0x" + mask.ToString("X", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The name of the number system, for a column header or a caption.
        /// </summary>
        /// <param name="octal">
        /// True for octal.
        /// </param>
        /// <returns>
        /// Hex or Octal.
        /// </returns>
        public static string Caption(bool octal) => octal ? "Octal" : "Hex";
    }
}
