//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Commands.Parsing
{
    /// <summary>
    /// Default <see cref="INumericParser"/> implementation. Recognises these
    /// prefixes:
    /// <list type="bullet">
    ///   <item><description><c>0x</c> or <c>$</c> — base 16 (hexadecimal).</description></item>
    ///   <item><description><c>0o</c> — base 8 (octal).</description></item>
    ///   <item><description><c>0b</c> — base 2 (binary).</description></item>
    ///   <item><description>No prefix — base 10 (decimal); leading zeros are allowed and do not trigger octal.</description></item>
    /// </list>
    /// </summary>
    public sealed class DefaultNumericParser : INumericParser
    {
        /// <summary>Shared stateless instance for convenience.</summary>
        public static readonly DefaultNumericParser Instance = new DefaultNumericParser();

        /// <inheritdoc/>
        public bool TryParseInt64(string text, out long value, out string? error)
        {
            if (text == null)
            {
                value = 0;
                error = "Numeric literal is null";
                return false;
            }

            string trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                value = 0;
                error = "Numeric literal is empty";
                return false;
            }

            int sign = 1;
            int start = 0;
            if (trimmed[0] == '+') { start = 1; }
            else if (trimmed[0] == '-') { start = 1; sign = -1; }

            if (start >= trimmed.Length)
            {
                value = 0;
                error = "Numeric literal has no digits";
                return false;
            }

            int baseVal = 10;
            int digitStart = start;

            if (trimmed[start] == '$')
            {
                baseVal = 16;
                digitStart = start + 1;
            }
            else if (start + 1 < trimmed.Length && trimmed[start] == '0')
            {
                char prefix = trimmed[start + 1];
                if (prefix == 'x' || prefix == 'X') { baseVal = 16; digitStart = start + 2; }
                else if (prefix == 'o' || prefix == 'O') { baseVal = 8; digitStart = start + 2; }
                else if (prefix == 'b' || prefix == 'B') { baseVal = 2; digitStart = start + 2; }
            }

            if (digitStart >= trimmed.Length)
            {
                value = 0;
                error = "Numeric literal has no digits after prefix";
                return false;
            }

            string digits = trimmed.Substring(digitStart);
            try
            {
                ulong unsigned = Convert.ToUInt64(digits, baseVal);
                if (sign < 0)
                {
                    if (unsigned > (ulong)long.MaxValue + 1UL)
                    {
                        value = 0;
                        error = "Numeric literal underflows Int64";
                        return false;
                    }
                    value = unchecked(-(long)unsigned);
                }
                else
                {
                    if (unsigned > (ulong)long.MaxValue)
                    {
                        value = 0;
                        error = "Numeric literal overflows Int64";
                        return false;
                    }
                    value = (long)unsigned;
                }
                error = null;
                return true;
            }
            catch (FormatException)
            {
                value = 0;
                error = "Invalid digits in base-" + baseVal.ToString(CultureInfo.InvariantCulture) + " literal: " + digits;
                return false;
            }
            catch (OverflowException)
            {
                value = 0;
                error = "Numeric literal overflows Int64";
                return false;
            }
        }
    }
}
