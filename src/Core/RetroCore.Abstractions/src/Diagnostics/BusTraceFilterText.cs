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
        /// Splits the text of an event into terms, for <see cref="BusTraceWatch"/>. As filter text, and
        /// two things more: a word may stand alone (<c>error</c>), and a value in quotation marks is
        /// one value with its spaces and commas (<c>text:"74,DRIVE NOT READY"</c>).
        /// </summary>
        /// <param name="text">
        /// The text; at least one term.
        /// </param>
        /// <param name="terms">
        /// Where the terms go, in the order written; one that stands alone has no values.
        /// </param>
        /// <param name="error">
        /// Why the text was refused, in plain words; empty when it was taken.
        /// </param>
        /// <returns>
        /// True when the text was taken.
        /// </returns>
        public static bool TryParseEvent(string? text, List<BusTraceFilterTerm> terms, out string error)
        {
            if (terms == null) throw new ArgumentNullException(nameof(terms));
            terms.Clear();
            error = string.Empty;
            string rest = text == null ? string.Empty : text.Trim();
            while (rest.Length > 0)
            {
                int end = 0;
                bool quoted = false;
                while (end < rest.Length && (quoted || (rest[end] != ' ' && rest[end] != '\t')))
                {
                    quoted ^= rest[end] == '"';
                    end++;
                }
                string word = rest.Substring(0, end);
                rest = rest.Substring(end).TrimStart();
                int colon = word.IndexOf(':');
                string[] values = colon < 0 ? Array.Empty<string>() : SplitValues(word.Substring(colon + 1));
                if (quoted || colon == 0 || (colon > 0 && values.Length == 0))
                {
                    error = quoted ? "The quotation marks in '" + word + "' are not closed." : "The term '" + word + "' has no " + (colon == 0 ? "name." : "value.");
                    terms.Clear();
                    return false;
                }
                terms.Add(new BusTraceFilterTerm((colon < 0 ? word : word.Substring(0, colon)).ToLowerInvariant(), values));
            }
            if (terms.Count == 0)
            {
                error = "Say which event.";
                return false;
            }
            return true;
        }

        // The values between commas; a comma between quotation marks belongs to the value.
        private static string[] SplitValues(string text)
        {
            List<string> values = new List<string>();
            int start = 0;
            bool quoted = false;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i == text.Length || (text[i] == ',' && !quoted))
                {
                    string value = text.Substring(start, i - start).Replace("\"", string.Empty, StringComparison.Ordinal);
                    if (value.Length > 0)
                    {
                        values.Add(value);
                    }
                    start = i + 1;
                }
                else if (text[i] == '"')
                {
                    quoted = !quoted;
                }
            }
            return values.ToArray();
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
