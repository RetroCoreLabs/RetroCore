//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// Changes a bus monitor filter one term at a time, for a window where the user clicks instead of typing:
    /// "show only this", "hide this". The filter stays a text, so what was clicked can be read, typed over and saved.
    /// </summary>
    public static class BusFilterEdit
    {
        /// <summary>
        /// Adds one term to a filter. A value for a key the filter already has, with the same sign, joins that
        /// term's values (<c>kind:bytes</c> plus <c>kind:lines</c> gives <c>kind:bytes,lines</c>); the same value
        /// under the other sign is taken out first, so "hide" undoes "show only" and the other way round.
        /// </summary>
        /// <param name="text">The filter now; null or empty for none.</param>
        /// <param name="term">The term: <c>key:value</c>, or <c>-key:value</c> to take those events away.</param>
        /// <returns>The new filter.</returns>
        public static string Add(string? text, string term)
        {
            if (term == null) throw new ArgumentNullException(nameof(term));
            List<string> words = new List<string>();
            Split(text ?? string.Empty, ' ', words);
            string added = term.Trim();
            if (added.Length == 0)
            {
                return string.Join(" ", words);
            }
            Read(added, out bool takesAway, out string key, out string value);
            if (value.Length == 0)
            {
                // A word alone has no values to join: it is there or it is not.
                if (IndexOfWord(words, added) < 0)
                {
                    words.Add(added);
                }
                return string.Join(" ", words);
            }

            List<string> values = new List<string>();
            int same = -1;
            for (int i = words.Count - 1; i >= 0; i--)
            {
                Read(words[i], out bool otherTakesAway, out string otherKey, out string otherValues);
                if (otherValues.Length == 0 || !string.Equals(otherKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (otherTakesAway == takesAway)
                {
                    same = i;
                    continue;
                }
                // The other sign: the value leaves that term, and the term goes when it was its only value.
                Split(otherValues, ',', values);
                int at = IndexOfWord(values, value);
                if (at < 0)
                {
                    continue;
                }
                values.RemoveAt(at);
                if (values.Count == 0)
                {
                    words.RemoveAt(i);
                    if (same > i)
                    {
                        same--;
                    }
                }
                else
                {
                    words[i] = (otherTakesAway ? "-" : string.Empty) + otherKey + ":" + string.Join(",", values);
                }
            }
            if (same < 0)
            {
                words.Add(added);
                return string.Join(" ", words);
            }
            Read(words[same], out _, out _, out string there);
            Split(there, ',', values);
            if (IndexOfWord(values, value) < 0)
            {
                words[same] = words[same] + "," + value;
            }
            return string.Join(" ", words);
        }

        /// <summary>
        /// Gives the terms that pick out one recorded event: one <c>key:value</c> for each field of the bus that says
        /// something about it, in the order of the fields. A window offers each as "show only" and as "hide".
        /// </summary>
        /// <param name="fields">The bus.</param>
        /// <param name="record">The event.</param>
        /// <param name="into">The list the terms are added to.</param>
        public static void TermsOf(IBusFilterFields fields, in BusTraceRecord record, List<string> into)
        {
            if (fields == null) throw new ArgumentNullException(nameof(fields));
            if (into == null) throw new ArgumentNullException(nameof(into));
            IReadOnlyList<BusFilterField> list = fields.FilterFields;
            for (int i = 0; i < list.Count; i++)
            {
                BusFilterField field = list[i];
                if (field.FirstOf >= 0)
                {
                    continue;   // a word for two other fields: those two are offered themselves
                }
                long number = fields.FilterFieldValue(in record, i);
                if (number == BusRecordFilter.NoValue)
                {
                    continue;
                }
                string value = field.WriteValue(number);
                if (value.Length > 0)
                {
                    into.Add(field.Key + ":" + value);
                }
            }
        }

        // Splits at a separator that is not inside quotation marks; empty parts are left out.
        private static void Split(string text, char separator, List<string> into)
        {
            into.Clear();
            StringBuilder part = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i <= text.Length; i++)
            {
                bool ends = i == text.Length || (!quoted && (text[i] == separator || (separator == ' ' && text[i] == '\t')));
                if (ends)
                {
                    if (part.Length > 0)
                    {
                        into.Add(part.ToString());
                        part.Clear();
                    }
                    continue;
                }
                quoted ^= text[i] == '"';
                part.Append(text[i]);
            }
        }

        // One word of a filter: its sign, its key and its values as they are written, quotation marks and all.
        private static void Read(string word, out bool takesAway, out string key, out string values)
        {
            takesAway = word.Length > 1 && word[0] == '-';
            string rest = takesAway ? word.Substring(1) : word;
            int colon = rest.IndexOf(':');
            key = colon < 0 ? rest : rest.Substring(0, colon);
            values = colon < 0 ? string.Empty : rest.Substring(colon + 1);
        }

        private static int IndexOfWord(List<string> words, string word)
        {
            for (int i = 0; i < words.Count; i++)
            {
                if (string.Equals(words[i], word, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }
    }
}
