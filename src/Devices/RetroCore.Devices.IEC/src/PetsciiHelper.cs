//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Minimal PETSCII helpers for directory names. CBM filenames are uppercase
    /// PETSCII padded with <c>$A0</c>; for the alphanumeric range used in names the
    /// PETSCII and ASCII code points coincide, so the conversion is largely a
    /// padding strip plus an upcase.
    /// </summary>
    public static class PetsciiHelper
    {
        /// <summary>The CBM filename padding byte (shifted space).</summary>
        public const byte ShiftedSpace = 0xA0;

        /// <summary>
        /// Convert a 16-byte CBM filename field to a trimmed string, stopping at the
        /// first <c>$A0</c> pad byte.
        /// </summary>
        /// <param name="field">The raw filename bytes.</param>
        /// <param name="offset">Start offset within <paramref name="field"/>.</param>
        /// <param name="length">Maximum length (typically 16).</param>
        /// <returns>The decoded name.</returns>
        public static string FromField(byte[] field, int offset, int length)
        {
            StringBuilder sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                byte b = field[offset + i];
                if (b == ShiftedSpace || b == 0x00)
                {
                    break;
                }
                sb.Append(ByteToChar(b));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Convert an ASCII host name to an uppercase PETSCII byte sequence (max 16),
        /// for presenting host folder files as CBM names.
        /// </summary>
        /// <param name="name">Host file name.</param>
        /// <returns>Up to 16 PETSCII bytes.</returns>
        public static byte[] ToCbmName(string name)
        {
            int len = name.Length > 16 ? 16 : name.Length;
            byte[] bytes = new byte[len];
            for (int i = 0; i < len; i++)
            {
                char c = char.ToUpperInvariant(name[i]);
                bytes[i] = (byte)(c & 0xFF);
            }
            return bytes;
        }

        /// <summary>
        /// Write a name into the directory program as PETSCII bytes (uppercase),
        /// truncated to 16 characters.
        /// </summary>
        /// <param name="name">The name to encode.</param>
        /// <param name="sink">Destination list.</param>
        public static void AppendName(string name, System.Collections.Generic.List<byte> sink)
        {
            int len = name.Length > 16 ? 16 : name.Length;
            for (int i = 0; i < len; i++)
            {
                sink.Add((byte)(char.ToUpperInvariant(name[i]) & 0xFF));
            }
        }

        private static char ByteToChar(byte b)
        {
            // Printable ASCII passes through; lowercase PETSCII ($41-$5A is upper).
            if (b >= 0x20 && b < 0x7F)
            {
                return (char)b;
            }
            return '?';
        }
    }
}
