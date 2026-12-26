//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// One term of a bus trace filter: a key and the values any of which may match, as in
    /// <c>port:3F8-3FF,2F8</c>.
    /// </summary>
    public readonly struct BusTraceFilterTerm
    {
        /// <summary>
        /// Builds a term.
        /// </summary>
        /// <param name="key">
        /// The key, in lower case.
        /// </param>
        /// <param name="values">
        /// The values, never empty.
        /// </param>
        public BusTraceFilterTerm(string key, string[] values)
        {
            Key = key;
            Values = values;
        }

        /// <summary>
        /// Gets the key, in lower case.
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// Gets the values.
        /// </summary>
        public string[] Values { get; }
    }

    /// <summary>
    /// Splits bus trace filter text into terms, the same way for every bus (section 3.4 of the
    /// bus tracing design). Terms are separated by spaces and all must match; inside a term the
    /// values are separated by commas and any may match. Each bus then compiles the terms it
    /// understands into its own cheap test, and refuses the rest.
    /// </summary>
    public static class BusTraceFilterText
    {
        /// <summary>
        /// Splits filter text into terms.
        /// </summary>
        /// <param name="text">
        /// The text; empty or null gives no terms.
        /// </param>
        /// <param name="terms">
        /// Where the terms go, in the order written.
        /// </param>
        /// <param name="error">
        /// Why the text was refused, in plain words; empty when it was taken.
        /// </param>
        /// <returns>
        /// True when every term has the shape <c>key:value[,value]</c>.
        /// </returns>
        public static bool TryParse(string? text, List<BusTraceFilterTerm> terms, out string error)
        {
            if (terms == null) throw new ArgumentNullException(nameof(terms));
            terms.Clear();
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            string[] words = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < words.Length; i++)
            {
                string word = words[i];
                int colon = word.IndexOf(':');
                if (colon <= 0 || colon == word.Length - 1)
                {
                    error = "'" + word + "' is not a filter term; write key:value, for example port:3F8-3FF.";
                    terms.Clear();
                    return false;
                }
                string key = word.Substring(0, colon).ToLowerInvariant();
                string[] values = word.Substring(colon + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (values.Length == 0)
                {
                    error = "The term '" + word + "' has no value.";
                    terms.Clear();
                    return false;
                }
                terms.Add(new BusTraceFilterTerm(key, values));
            }
            return true;
        }

        /// <summary>
        /// Reads a hex number or a hex range, the way PC port numbers are written: <c>3F8</c>,
        /// <c>3F8h</c>, <c>0x3F8</c>, or two of those joined by a dash.
        /// </summary>
        /// <param name="value">
        /// The text.
        /// </param>
        /// <param name="first">
        /// The first number of the range.
        /// </param>
        /// <param name="last">
        /// The last number of the range; equal to <paramref name="first"/> for a single number.
        /// </param>
        /// <returns>
        /// True when the text is a number or a range whose first number is not above its last.
        /// </returns>
        public static bool TryParseHexRange(string value, out uint first, out uint last)
        {
            first = 0;
            last = 0;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            int dash = value.IndexOf('-');
            if (dash < 0)
            {
                if (!TryParseHex(value, out first)) return false;
                last = first;
                return true;
            }
            if (!TryParseHex(value.Substring(0, dash), out first)) return false;
            if (!TryParseHex(value.Substring(dash + 1), out last)) return false;
            return first <= last;
        }

        // One hex number, with an optional 0x in front or h behind.
        private static bool TryParseHex(string text, out uint number)
        {
            string digits = text.Trim();
            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                digits = digits.Substring(2);
            }
            else if (digits.EndsWith("h", StringComparison.OrdinalIgnoreCase))
            {
                digits = digits.Substring(0, digits.Length - 1);
            }
            return uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number);
        }
    }
}
