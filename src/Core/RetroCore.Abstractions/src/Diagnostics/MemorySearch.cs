//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>Reads one byte for a debugger without side effects, e.g. a CPU's debugger read path.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The byte.</returns>
    public delegate byte DebugByteReader(uint address);

    /// <summary>
    /// Finds a byte pattern in a machine's memory through a side-effect-free reader. Shared by every
    /// front end that offers "find in memory" (the Avalonia debugger's Memory panel, a Cli command),
    /// so they parse the same pattern syntax and find the same hits.
    /// </summary>
    /// <remarks>
    /// The scan is a plain linear compare, one byte at a time through the reader. Callers bound the
    /// span they ask for: a 32-bit address space is not scanned in one call, and the caller holds
    /// whatever lock the reader needs for the whole call.
    /// </remarks>
    public static class MemorySearch
    {
        /// <summary>
        /// Turn search text into bytes: hex pairs (spaces, commas and tabs allowed, an optional
        /// <c>0x</c>) or the ASCII bytes of the text itself.
        /// </summary>
        /// <param name="text">What the user typed.</param>
        /// <param name="asText">True to take the text literally, false to read it as hex.</param>
        /// <param name="error">Why it could not be read, or empty.</param>
        /// <returns>The pattern, or null when <paramref name="error"/> says why not.</returns>
        public static byte[]? TryParsePattern(string? text, bool asText, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrEmpty(text))
            {
                error = "Type something to search for.";
                return null;
            }

            if (asText)
            {
                byte[] ascii = new byte[text.Length];
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c > 0xFF)
                    {
                        error = "Only characters 0..255 can be searched as bytes.";
                        return null;
                    }

                    ascii[i] = (byte)c;
                }

                return ascii;
            }

            StringBuilder digits = new StringBuilder(text.Length);
            string trimmed = text.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(2);
            }

            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c == ' ' || c == ',' || c == '\t') continue;
                if (Uri.IsHexDigit(c))
                {
                    digits.Append(c);
                    continue;
                }

                error = "'" + c + "' is not a hex digit. Switch to Text to search for words.";
                return null;
            }

            if (digits.Length == 0 || (digits.Length & 1) != 0)
            {
                error = "Hex needs whole bytes: an even number of digits, e.g. DE AD.";
                return null;
            }

            byte[] bytes = new byte[digits.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = byte.Parse(digits.ToString(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }

            return bytes;
        }

        /// <summary>
        /// Linear scan for a pattern between two addresses, both inclusive.
        /// </summary>
        /// <param name="reader">Side-effect-free byte reader.</param>
        /// <param name="pattern">Bytes to find; empty finds nothing.</param>
        /// <param name="start">First address of the span.</param>
        /// <param name="end">Last address of the span.</param>
        /// <param name="forward">True returns the lowest hit, false the highest.</param>
        /// <returns>Address of the first byte of the match, or -1.</returns>
        public static long Find(DebugByteReader reader, byte[] pattern, uint start, uint end, bool forward)
        {
            if (reader == null) throw new ArgumentNullException(nameof(reader));
            if (pattern == null) throw new ArgumentNullException(nameof(pattern));
            if (pattern.Length == 0) return -1;
            if (end < start) return -1;
            ulong span = (ulong)end - start + 1;
            if (span < (ulong)pattern.Length) return -1;
            ulong lastStart = (ulong)end - (ulong)pattern.Length + 1;

            if (forward)
            {
                for (ulong a = start; a <= lastStart; a++)
                {
                    if (MatchesAt(reader, pattern, (uint)a)) return (long)a;
                }
            }
            else
            {
                for (ulong a = lastStart; ; a--)
                {
                    if (MatchesAt(reader, pattern, (uint)a)) return (long)a;
                    if (a == start) break;
                }
            }

            return -1;
        }

        /// <summary>Compare the pattern against memory at one address.</summary>
        /// <param name="reader">Side-effect-free byte reader.</param>
        /// <param name="pattern">Bytes to match.</param>
        /// <param name="address">Where the first byte must be.</param>
        /// <returns>True on a full match.</returns>
        public static bool MatchesAt(DebugByteReader reader, byte[] pattern, uint address)
        {
            for (int i = 0; i < pattern.Length; i++)
            {
                if (reader(address + (uint)i) != pattern[i]) return false;
            }

            return true;
        }
    }
}
