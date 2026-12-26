//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

namespace RetroCore.Abstractions.Text
{
    /// <summary>
    /// Formats a byte count as a short size for people to read, such as <c>16 KB</c> or <c>1.5 MB</c>.
    /// </summary>
    /// <remarks>
    /// The one size formatter every host, window and report uses, so a size reads the same wherever
    /// it is shown. Units are powers of 1024 (B, KB, MB, GB). The largest unit that the value reaches
    /// is used; a whole number of that unit prints with no decimals, anything else with up to two.
    /// Output is culture-invariant, so a decimal point is always a dot.
    /// </remarks>
    public static class ByteSizeFormatter
    {
        /// <summary>
        /// Bytes in one kilobyte.
        /// </summary>
        public const long Kilobyte = 1024L;

        /// <summary>
        /// Bytes in one megabyte.
        /// </summary>
        public const long Megabyte = Kilobyte * 1024L;

        /// <summary>
        /// Bytes in one gigabyte.
        /// </summary>
        public const long Gigabyte = Megabyte * 1024L;

        /// <summary>
        /// Formats a byte count.
        /// </summary>
        /// <param name="bytes">
        /// The size in bytes. A negative value is printed as plain bytes.
        /// </param>
        /// <returns>
        /// For example <c>768 B</c>, <c>16 KB</c>, <c>1.5 MB</c> or <c>2 GB</c>.
        /// </returns>
        public static string Format(long bytes)
        {
            if (bytes >= Gigabyte)
            {
                return InUnit(bytes, Gigabyte, " GB");
            }
            if (bytes >= Megabyte)
            {
                return InUnit(bytes, Megabyte, " MB");
            }
            if (bytes >= Kilobyte)
            {
                return InUnit(bytes, Kilobyte, " KB");
            }
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        /// <summary>
        /// Formats an unsigned byte count, for address-space sizes that can exceed a signed long.
        /// </summary>
        /// <param name="bytes">
        /// The size in bytes.
        /// </param>
        /// <returns>
        /// The same text as <see cref="Format(long)"/>; a value above <see cref="long.MaxValue"/> is
        /// shown in gigabytes.
        /// </returns>
        public static string Format(ulong bytes)
        {
            if (bytes > long.MaxValue)
            {
                return ((double)bytes / Gigabyte).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
            }
            return Format((long)bytes);
        }

        /// <summary>
        /// Writes <paramref name="bytes"/> as a count of <paramref name="unit"/>, followed by <paramref name="suffix"/>.
        /// </summary>
        /// <param name="bytes">
        /// The size in bytes.
        /// </param>
        /// <param name="unit">
        /// Bytes per unit.
        /// </param>
        /// <param name="suffix">
        /// The unit text, with its leading space.
        /// </param>
        /// <returns>
        /// The whole number of units, or the value with up to two decimals.
        /// </returns>
        private static string InUnit(long bytes, long unit, string suffix)
        {
            if (bytes % unit == 0)
            {
                return (bytes / unit).ToString(CultureInfo.InvariantCulture) + suffix;
            }
            return ((double)bytes / unit).ToString("0.##", CultureInfo.InvariantCulture) + suffix;
        }
    }
}
