//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// Gives the words a bus says about one recorded event, for the term <c>text:</c> of a filter.
    /// </summary>
    /// <param name="record">The event.</param>
    /// <returns>The words, as the dump and the window show them.</returns>
    public delegate string BusRecordText(in BusTraceRecord record);

    /// <summary>
    /// A filter over the recorded events of one bus, the same for every kind of bus: made from filter text and the
    /// fields the bus hands out (<see cref="IBusFilterFields"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Terms are separated by spaces. A term <c>key:value,value</c> keeps only the events whose field has one of the
    /// values; with a minus sign in front, <c>-key:value</c>, it takes those events away. Every term must agree. A
    /// field that says nothing about an event (the port of an interrupt) has none of the values: <c>port:60</c> does
    /// not show the interrupt, <c>-port:60</c> leaves it.
    /// <c>text:"words"</c> looks for the words in what the bus says about the event, upper and lower case alike.
    /// </para>
    /// <para>
    /// It is used in two places. For what is shown, the whole filter (<see cref="TryCompile"/>). For what is recorded,
    /// a bus keeps its own fast test for the keeping terms on its own keys and hands this class only the other terms
    /// (<see cref="TryCompileForRecording"/>), so recording costs nothing more while no such term is set.
    /// </para>
    /// <para>
    /// The filter does not change after it is made, so one thread may make it and another use it.
    /// </para>
    /// </remarks>
    public sealed class BusRecordFilter
    {
        // ── Fields ──

        private readonly IBusFilterFields _fields;
        private readonly BusRecordText? _describe;
        private readonly Term[] _terms;

        // ── Constants ──

        /// <summary>
        /// What <see cref="IBusFilterFields.FilterFieldValue"/> gives for a field that says nothing about an event.
        /// </summary>
        public const long NoValue = long.MinValue;

        // The key of the term that looks in the words of an event. No bus has a field of that name.
        private const string TextKey = "text";

        // The field number of the text term.
        private const int TextField = -1;

        // ── Constructors ──

        private BusRecordFilter(IBusFilterFields fields, BusRecordText? describe, Term[] terms, string text)
        {
            _fields = fields;
            _describe = describe;
            _terms = terms;
            Text = text;
        }

        // ── Properties ──

        /// <summary>Gets the text the filter was made from, trimmed; empty for a filter that shows everything.</summary>
        public string Text { get; }

        /// <summary>Gets whether the filter has no term: it shows everything and takes nothing away.</summary>
        public bool IsEmpty => _terms.Length == 0;

        // ── Public methods ──

        /// <summary>
        /// Makes a filter for what is shown from filter text.
        /// </summary>
        /// <param name="text">The text; empty or null gives a filter that shows everything.</param>
        /// <param name="fields">The bus whose events are filtered.</param>
        /// <param name="describe">What the bus says about an event, for <c>text:</c>; null when the bus has no words, and <c>text:</c> is then refused.</param>
        /// <param name="filter">The filter; null when the text was refused.</param>
        /// <param name="error">Why the text was refused, in plain words; empty when it was taken.</param>
        /// <returns>True when the text was taken.</returns>
        public static bool TryCompile(string? text, IBusFilterFields fields, BusRecordText? describe, out BusRecordFilter? filter, out string error)
        {
            if (fields == null) throw new ArgumentNullException(nameof(fields));
            filter = null;
            List<BusTraceFilterTerm> written = new List<BusTraceFilterTerm>();
            if (!BusTraceFilterText.TryParseShown(text, written, out error))
            {
                return false;
            }
            List<Term> terms = new List<Term>();
            for (int i = 0; i < written.Count; i++)
            {
                if (!TryCompileTerm(written[i], fields, describe != null, out Term term, out error))
                {
                    return false;
                }
                terms.Add(term);
            }
            filter = new BusRecordFilter(fields, describe, terms.ToArray(), text == null ? string.Empty : text.Trim());
            return true;
        }

        /// <summary>
        /// Makes the filter a bus's recorder asks while it records. The bus keeps its own fast test for the keeping
        /// terms on its own keys; every other term goes into this filter: the terms that take away, and keeping terms
        /// on a field the bus's own test does not know.
        /// </summary>
        /// <param name="terms">All terms of the recording filter, as <see cref="BusTraceFilterText.TryParse"/> gave them.</param>
        /// <param name="fields">The bus; null when the bus hands out no fields, and only terms for its own test are then taken.</param>
        /// <param name="ownKeys">The keys the bus's own test takes as keeping terms.</param>
        /// <param name="own">Where the terms for the bus's own test go; cleared first.</param>
        /// <param name="shared">The filter of the other terms, for <see cref="BusTraceRecorder.Filter"/>; null when there is none.</param>
        /// <param name="error">Why a term was refused, in plain words; empty when all were taken.</param>
        /// <returns>True when every term that is not for the bus's own test was taken.</returns>
        public static bool TryCompileForRecording(IReadOnlyList<BusTraceFilterTerm> terms, IBusFilterFields? fields, string[] ownKeys, List<BusTraceFilterTerm> own,
            out BusRecordFilter? shared, out string error)
        {
            if (terms == null) throw new ArgumentNullException(nameof(terms));
            if (ownKeys == null) throw new ArgumentNullException(nameof(ownKeys));
            if (own == null) throw new ArgumentNullException(nameof(own));
            own.Clear();
            shared = null;
            error = string.Empty;
            List<Term>? others = null;
            for (int i = 0; i < terms.Count; i++)
            {
                BusTraceFilterTerm written = terms[i];
                bool isOwn = !written.TakesAway && Array.IndexOf(ownKeys, written.Key) >= 0;
                if (isOwn || (fields == null && !written.TakesAway))
                {
                    own.Add(written);   // a key nobody knows is refused by the bus, in its own words
                    continue;
                }
                if (fields == null)
                {
                    error = "This bus cannot take things away from what it records; '-" + written.Key + ":' is refused.";
                    return false;
                }
                if (!TryCompileTerm(written, fields, false, out Term term, out error))
                {
                    return false;
                }
                others ??= new List<Term>();
                others.Add(term);
            }
            if (others != null)
            {
                shared = new BusRecordFilter(fields!, null, others.ToArray(), string.Empty);
            }
            return true;
        }

        /// <summary>
        /// Says which fields a bus filters on, for a help text.
        /// </summary>
        /// <param name="fields">The bus.</param>
        /// <returns>One line for each field: its keys, what it is and which values it takes.</returns>
        public static string DescribeFields(IBusFilterFields fields)
        {
            if (fields == null) throw new ArgumentNullException(nameof(fields));
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            IReadOnlyList<BusFilterField> list = fields.FilterFields;
            for (int i = 0; i < list.Count; i++)
            {
                BusFilterField field = list[i];
                text.Append(field.Key).Append(':');
                for (int k = 0; k < field.OtherKeys.Length; k++)
                {
                    text.Append(k == 0 ? " (also " : ", ").Append(field.OtherKeys[k]).Append(':');
                }
                if (field.OtherKeys.Length > 0)
                {
                    text.Append(')');
                }
                text.Append("  ").Append(field.Description).Append(". Takes ").Append(field.ValueWords()).Append('.').Append('\n');
            }
            return text.ToString();
        }

        /// <summary>Names the keys a bus can be filtered on, on one line.</summary>
        /// <param name="fields">The bus.</param>
        /// <returns>The first key of each field with its colon, commas between: <c>kind:, port:, card:</c>.</returns>
        public static string DescribeKeys(IBusFilterFields fields)
        {
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            IReadOnlyList<BusFilterField> list = fields.FilterFields;
            for (int i = 0; i < list.Count; i++)
            {
                text.Append(i > 0 ? ", " : string.Empty).Append(list[i].Key).Append(':');
            }
            return text.ToString();
        }

        /// <summary>
        /// Says whether an event is shown: every keeping term agrees and no term takes it away.
        /// </summary>
        /// <param name="record">The event.</param>
        /// <returns>True when it is shown.</returns>
        public bool Shows(in BusTraceRecord record)
        {
            Term[] terms = _terms;
            for (int i = 0; i < terms.Length; i++)
            {
                // A field that says nothing about the event (-1) matches no value: a keeping term does not show
                // the event, a term that takes away leaves it.
                bool matches = Matches(terms[i], record) == 1;
                if (matches == terms[i].TakesAway)
                {
                    return false;
                }
            }
            return true;
        }

        // ── Private methods ──

        // 1 when the term's values match the event, 0 when they do not, -1 when the field says nothing about it.
        private int Matches(in Term term, in BusTraceRecord record)
        {
            if (term.Field == TextField)
            {
                string words = _describe!(record);
                for (int i = 0; i < term.Texts!.Length; i++)
                {
                    if (words.IndexOf(term.Texts[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return 1;
                    }
                }
                return 0;
            }
            int first = MatchesField(term, record, term.Field);
            if (term.SecondField < 0 || first == 1)
            {
                return first;
            }
            // A field that stands for two: the one or the other.
            int second = MatchesField(term, record, term.SecondField);
            return second == 1 ? 1 : first < 0 ? second : 0;
        }

        // The same for one field of the bus.
        private int MatchesField(in Term term, in BusTraceRecord record, int field)
        {
            long value = _fields.FilterFieldValue(record, field);
            if (value == NoValue)
            {
                return -1;
            }
            if (term.Firsts == null)
            {
                return value >= 0 && value <= 62 && ((term.Mask >> (int)value) & 1) != 0 ? 1 : 0;
            }
            for (int i = 0; i < term.Firsts.Length; i++)
            {
                if (value >= term.Firsts[i] && value <= term.Lasts![i])
                {
                    return 1;
                }
            }
            return 0;
        }

        private static bool TryCompileTerm(in BusTraceFilterTerm written, IBusFilterFields fields, bool hasWords, out Term term, out string error)
        {
            term = default;
            error = string.Empty;
            if (written.Key == TextKey && FieldOf(fields, TextKey) < 0)
            {
                if (!hasWords || written.Values.Length == 0)
                {
                    error = hasWords ? "text: needs the words to look for, as in text:\"not ready\"." : "text: cannot be used here; it looks in the words of recorded events.";
                    return false;
                }
                term = new Term(TextField, -1, written.TakesAway, 0, null, null, written.Values);
                return true;
            }
            int index = FieldOf(fields, written.Key);
            if (index < 0)
            {
                error = "This bus has no '" + written.Key + ":'. It knows: " + DescribeKeys(fields) + ".";
                return false;
            }
            BusFilterField field = fields.FilterFields[index];
            if (written.Values.Length == 0)
            {
                error = "The term '" + written.Key + "' has no value. It takes " + field.ValueWords() + ".";
                return false;
            }
            long mask = 0;
            long[]? firsts = field.Form == BusFilterFieldForm.Names ? null : new long[written.Values.Length];
            long[]? lasts = firsts == null ? null : new long[written.Values.Length];
            for (int i = 0; i < written.Values.Length; i++)
            {
                if (!field.TryReadValue(written.Values[i], out long bits, out long first, out long last, out error))
                {
                    return false;
                }
                mask |= bits;
                if (firsts != null)
                {
                    firsts[i] = first;
                    lasts![i] = last;
                }
            }
            term = field.FirstOf >= 0
                ? new Term(field.FirstOf, field.SecondOf, written.TakesAway, mask, firsts, lasts, null)
                : new Term(index, -1, written.TakesAway, mask, firsts, lasts, null);
            return true;
        }

        private static int FieldOf(IBusFilterFields fields, string key)
        {
            IReadOnlyList<BusFilterField> list = fields.FilterFields;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Answers(key))
                {
                    return i;
                }
            }
            return -1;
        }

        // ── Nested types ──

        // One compiled term: a field, and the names (as a mask) or the ranges of numbers it matches.
        private readonly struct Term
        {
            public Term(int field, int secondField, bool takesAway, long mask, long[]? firsts, long[]? lasts, string[]? texts)
            {
                Field = field;
                SecondField = secondField;
                TakesAway = takesAway;
                Mask = mask;
                Firsts = firsts;
                Lasts = lasts;
                Texts = texts;
            }

            public int Field { get; }

            // The second field of a term on a field that stands for two; -1 otherwise.
            public int SecondField { get; }

            public bool TakesAway { get; }

            public long Mask { get; }

            public long[]? Firsts { get; }

            public long[]? Lasts { get; }

            public string[]? Texts { get; }
        }
    }
}
