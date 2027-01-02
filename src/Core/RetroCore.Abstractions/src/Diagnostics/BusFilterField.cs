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
    /// <summary>
    /// One thing a bus can filter on: its key, what it means and which values it takes. A bus hands out a list of
    /// these (<see cref="IBusFilterFields"/>), so the commands, the MCP tools and the window can show and check a
    /// filter without knowing the bus.
    /// </summary>
    public sealed class BusFilterField
    {
        // ── Constructors ──

        private BusFilterField(string key, string description, BusFilterFieldForm form, BusFilterValue[] values, long lowest, long highest, string[] otherKeys)
        {
            Key = key;
            Description = description;
            Form = form;
            Values = values;
            Lowest = lowest;
            Highest = highest;
            OtherKeys = otherKeys ?? Array.Empty<string>();
        }

        // ── Properties ──

        /// <summary>Gets the key, in lower case, as in <c>port</c> for <c>port:3F8</c>.</summary>
        public string Key { get; }

        /// <summary>Gets the other keys that mean the same, as <c>who</c> beside <c>card</c>.</summary>
        public string[] OtherKeys { get; }

        /// <summary>Gets what the field is, in plain words.</summary>
        public string Description { get; }

        /// <summary>Gets how the values are written.</summary>
        public BusFilterFieldForm Form { get; }

        /// <summary>Gets the names the field takes; empty for a field of numbers.</summary>
        public BusFilterValue[] Values { get; }

        /// <summary>Gets the lowest number a field of numbers takes.</summary>
        public long Lowest { get; }

        /// <summary>Gets the highest number a field of numbers takes.</summary>
        public long Highest { get; }

        /// <summary>
        /// Gets the index of the first of the two fields this one stands for, or -1 for a field with a number of its
        /// own. A field made by <see cref="OfEither"/> matches when one of its two fields has the value, as
        /// <c>station:</c> for the sender or the receiver; the bus is never asked for its own number.
        /// </summary>
        public int FirstOf { get; private set; } = -1;

        /// <summary>Gets the index of the second of the two fields this one stands for, or -1.</summary>
        public int SecondOf { get; private set; } = -1;

        // ── Public methods ──

        /// <summary>
        /// Builds a field whose values are names. The number of such a field is 0 to 62: the bit of
        /// <see cref="BusFilterValue.Mask"/> that stands for it.
        /// </summary>
        /// <param name="key">The key, in lower case.</param>
        /// <param name="description">What the field is, in plain words.</param>
        /// <param name="values">The names.</param>
        /// <param name="otherKeys">Other keys that mean the same.</param>
        /// <returns>The field.</returns>
        public static BusFilterField OfNames(string key, string description, BusFilterValue[] values, params string[] otherKeys)
        {
            return new BusFilterField(key, description, BusFilterFieldForm.Names, values ?? Array.Empty<BusFilterValue>(), 0, 62, otherKeys);
        }

        /// <summary>
        /// Builds a field whose values are numbers written in hex.
        /// </summary>
        /// <param name="key">The key, in lower case.</param>
        /// <param name="description">What the field is, in plain words.</param>
        /// <param name="lowest">The lowest number.</param>
        /// <param name="highest">The highest number.</param>
        /// <param name="otherKeys">Other keys that mean the same.</param>
        /// <returns>The field.</returns>
        public static BusFilterField OfHex(string key, string description, long lowest, long highest, params string[] otherKeys)
        {
            return new BusFilterField(key, description, BusFilterFieldForm.HexNumber, Array.Empty<BusFilterValue>(), lowest, highest, otherKeys);
        }

        /// <summary>
        /// Builds a field whose values are numbers written in decimal.
        /// </summary>
        /// <param name="key">The key, in lower case.</param>
        /// <param name="description">What the field is, in plain words.</param>
        /// <param name="lowest">The lowest number.</param>
        /// <param name="highest">The highest number.</param>
        /// <param name="otherKeys">Other keys that mean the same.</param>
        /// <returns>The field.</returns>
        public static BusFilterField OfDecimal(string key, string description, long lowest, long highest, params string[] otherKeys)
        {
            return new BusFilterField(key, description, BusFilterFieldForm.DecimalNumber, Array.Empty<BusFilterValue>(), lowest, highest, otherKeys);
        }

        /// <summary>
        /// Builds a field that stands for two others of the same kind: it matches an event when the one or the other
        /// has the value, as <c>station:</c> for the station that sends or the one that receives.
        /// </summary>
        /// <param name="key">The key, in lower case.</param>
        /// <param name="description">What the field is, in plain words.</param>
        /// <param name="like">One of the two fields: its values are the values of this one.</param>
        /// <param name="first">The index of the first field in the list of the bus.</param>
        /// <param name="second">The index of the second field in the list of the bus.</param>
        /// <param name="otherKeys">Other keys that mean the same.</param>
        /// <returns>The field.</returns>
        public static BusFilterField OfEither(string key, string description, BusFilterField like, int first, int second, params string[] otherKeys)
        {
            if (like == null) throw new ArgumentNullException(nameof(like));
            return new BusFilterField(key, description, like.Form, like.Values, like.Lowest, like.Highest, otherKeys)
            {
                FirstOf = first,
                SecondOf = second,
            };
        }

        /// <summary>
        /// Says whether a key written in a filter means this field.
        /// </summary>
        /// <param name="key">The key, in lower case.</param>
        /// <returns>True when it is the key of the field or one of its other keys.</returns>
        public bool Answers(string key)
        {
            if (key == Key)
            {
                return true;
            }
            for (int i = 0; i < OtherKeys.Length; i++)
            {
                if (OtherKeys[i] == key)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Reads one value written for this field.
        /// </summary>
        /// <param name="text">The value as written: a name, a number or a range <c>first-last</c>.</param>
        /// <param name="mask">For a field of names: the numbers the name stands for, one bit each.</param>
        /// <param name="first">For a field of numbers: the first number of the range.</param>
        /// <param name="last">For a field of numbers: the last number of the range.</param>
        /// <param name="error">Why the value was refused, in plain words; empty when it was taken.</param>
        /// <returns>True when the value was taken.</returns>
        public bool TryReadValue(string text, out long mask, out long first, out long last, out string error)
        {
            mask = 0;
            first = 0;
            last = 0;
            error = string.Empty;
            string value = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (Form == BusFilterFieldForm.Names)
            {
                for (int i = 0; i < Values.Length; i++)
                {
                    if (Names(Values[i], value))
                    {
                        mask = Values[i].Mask;
                        return true;
                    }
                }
                error = "'" + text + "' is not a value for " + Key + ":. It takes " + ValueWords() + ".";
                return false;
            }

            int dash = value.IndexOf('-', value.Length > 0 ? 1 : 0);
            bool read = dash < 0
                ? TryReadNumber(value, out first)
                : TryReadNumber(value.Substring(0, dash), out first) & TryReadNumber(value.Substring(dash + 1), out last);
            if (dash < 0)
            {
                last = first;
            }
            if (!read || first > last || first < Lowest || last > Highest)
            {
                error = "'" + text + "' is not a value for " + Key + ":. It takes " + ValueWords() + ".";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Writes one number of this field as a filter takes it back: the name for a field of names, hex or decimal
        /// for a field of numbers.
        /// </summary>
        /// <param name="number">The number, as <see cref="IBusFilterFields.FilterFieldValue"/> gives it.</param>
        /// <returns>The text; empty when a field of names has no name for the number.</returns>
        public string WriteValue(long number)
        {
            if (Form == BusFilterFieldForm.Names)
            {
                if (number < 0 || number > 62)
                {
                    return string.Empty;
                }
                for (int i = 0; i < Values.Length; i++)
                {
                    if (Values[i].Mask == 1L << (int)number)
                    {
                        return Values[i].Name;
                    }
                }
                return string.Empty;
            }
            return Form == BusFilterFieldForm.HexNumber
                ? number.ToString("X", CultureInfo.InvariantCulture)
                : number.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Says which values the field takes, for a help text: the names, or the range of numbers.
        /// </summary>
        /// <returns>For example <c>read, write, fetch</c> or <c>a hex number 0 to FFFF, or a range of them</c>.</returns>
        public string ValueWords()
        {
            if (Form == BusFilterFieldForm.Names)
            {
                System.Text.StringBuilder names = new System.Text.StringBuilder();
                for (int i = 0; i < Values.Length; i++)
                {
                    if (i > 0)
                    {
                        names.Append(", ");
                    }
                    names.Append(Values[i].Name);
                }
                return names.ToString();
            }
            bool hex = Form == BusFilterFieldForm.HexNumber;
            return (hex ? "a hex number " : "a number ")
                + Lowest.ToString(hex ? "X" : "D", CultureInfo.InvariantCulture) + " to "
                + Highest.ToString(hex ? "X" : "D", CultureInfo.InvariantCulture) + ", or a range of them";
        }

        // ── Private methods ──

        private static bool Names(in BusFilterValue value, string text)
        {
            if (value.Name == text)
            {
                return true;
            }
            for (int i = 0; i < value.OtherNames.Length; i++)
            {
                if (value.OtherNames[i] == text)
                {
                    return true;
                }
            }
            return false;
        }

        // One number in the form of the field; hex may have 0x in front or h behind.
        private bool TryReadNumber(string text, out long number)
        {
            string digits = text.Trim();
            if (Form == BusFilterFieldForm.DecimalNumber)
            {
                return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number);
            }
            if (digits.StartsWith("0x", StringComparison.Ordinal))
            {
                digits = digits.Substring(2);
            }
            else if (digits.EndsWith("h", StringComparison.Ordinal))
            {
                digits = digits.Substring(0, digits.Length - 1);
            }
            return long.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out number) && number >= 0;
        }
    }
}
