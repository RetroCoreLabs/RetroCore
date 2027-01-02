//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A filter for the transfers of a bus (a LOAD, a disk read, a printed line): which are shown and which are
    /// hidden. It is written as the filter of the records is (<see cref="BusRecordFilter"/>: terms with spaces
    /// between, a minus sign in front hides), in words that are the same for every bus, because every bus tells
    /// its transfers in the same form (<see cref="BusTransferRow"/>).
    /// </summary>
    /// <remarks>
    /// The words: <c>device:</c>, <c>channel:</c>, <c>result:</c> (ok, failed, note, going), <c>bytes:</c>,
    /// <c>block:</c> and <c>text:"words"</c>, which looks in what the transfer is, how it went, its result and
    /// its cause. One matcher does the work for records and transfers: this class hands the values of the
    /// transfer in hand to the shared one. Use one from one thread.
    /// </remarks>
    public sealed class BusTransferShown : IBusFilterFields
    {
        /// <summary>The kind saved filters for transfers are kept under; they fit every bus.</summary>
        public const string SavedKind = "transfer";

        private const int FieldDevice = 0;
        private const int FieldChannel = 1;
        private const int FieldResult = 2;
        private const int FieldBytes = 3;
        private const int FieldBlock = 4;

        // The largest count or block number a term can name: far above any disk, and short enough to read in a refusal.
        private const long MostCounted = 999_999_999_999;

        private const int ResultOk = 0;
        private const int ResultFailed = 1;
        private const int ResultNote = 2;
        private const int ResultGoing = 3;

        private static readonly BusFilterField[] s_fields =
        {
            BusFilterField.OfDecimal("device", "the device the transfer is with, as the bus numbers it", 0, 255, "who", "drive", "target"),
            BusFilterField.OfDecimal("channel", "the channel on the device, on a bus that has channels", 0, 255),
            BusFilterField.OfNames("result", "how the transfer ended", new[]
            {
                new BusFilterValue("ok", 1L << ResultOk, "finished as asked"),
                new BusFilterValue("failed", 1L << ResultFailed, "went wrong", "error"),
                new BusFilterValue("note", 1L << ResultNote, "ended otherwise than asked for a reason that is no fault, e.g. no disc in the drive"),
                new BusFilterValue("going", 1L << ResultGoing, "not finished yet"),
            }),
            BusFilterField.OfDecimal("bytes", "how many bytes of data went over, both ways together", 0, MostCounted),
            BusFilterField.OfDecimal("block", "the first block, for a transfer that is about blocks", 0, MostCounted),
        };

        // The shared matcher, which asks this object for the values of the transfer in hand; null shows everything.
        private BusRecordFilter? _filter;
        private BusTransferRow? _row;

        private BusTransferShown(bool onlyTakesAway)
        {
            OnlyTakesAway = onlyTakesAway;
        }

        /// <summary>Gets a filter that shows every transfer.</summary>
        public static BusTransferShown Everything { get; } = new BusTransferShown(true);

        /// <summary>Gets the words a filter for transfers is written in.</summary>
        public static IBusFilterFields Fields => Everything;

        /// <inheritdoc/>
        public IReadOnlyList<BusFilterField> FilterFields => s_fields;

        /// <summary>Gets the filter as it is written; empty when every transfer is shown.</summary>
        public string Text => _filter?.Text ?? string.Empty;

        /// <summary>Gets whether every transfer is shown.</summary>
        public bool IsEmpty => _filter == null || _filter.IsEmpty;

        /// <summary>
        /// Gets whether the filter only hides: every term has a minus sign, or there is none. Such a filter leaves
        /// the marks between the transfers in the list.
        /// </summary>
        public bool OnlyTakesAway { get; }

        /// <summary>Makes a filter from its text.</summary>
        /// <param name="text">The filter, e.g. <c>device:8 -result:ok</c>; empty or null shows everything.</param>
        /// <param name="shown">The filter; <see cref="Everything"/> when the text is refused.</param>
        /// <param name="error">Why it was refused, with the words there are; empty when it was taken.</param>
        /// <returns>True when the text is a filter for transfers.</returns>
        public static bool TryMake(string? text, out BusTransferShown shown, out string error)
        {
            string trimmed = (text ?? string.Empty).Trim();
            shown = Everything;
            error = string.Empty;
            if (trimmed.Length == 0)
            {
                return true;
            }
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();
            bool onlyTakesAway = BusTraceFilterText.TryParseShown(trimmed, terms, out _);
            for (int i = 0; i < terms.Count; i++)
            {
                onlyTakesAway &= terms[i].TakesAway;
            }
            BusTransferShown made = new BusTransferShown(onlyTakesAway);
            if (!BusRecordFilter.TryCompile(trimmed, made, made.Words, out made._filter, out error))
            {
                made._filter = null;
                return false;
            }
            shown = made;
            return true;
        }

        /// <summary>Gives one <c>word:value</c> for each thing a transfer holds, for a menu that shows only or hides.</summary>
        /// <param name="row">The transfer.</param>
        /// <param name="into">Given the terms.</param>
        public static void TermsOf(BusTransferRow row, List<string> into)
        {
            BusTransferShown reader = new BusTransferShown(true) { _row = row };
            BusTraceRecord none = default;
            BusFilterEdit.TermsOf(reader, in none, into);
        }

        /// <summary>Says whether a transfer is shown.</summary>
        /// <param name="row">The transfer.</param>
        /// <returns>True when every keeping term fits it and no term hides it.</returns>
        public bool Shows(BusTransferRow row)
        {
            if (_filter == null)
            {
                return true;
            }
            _row = row;
            BusTraceRecord none = default;
            return _filter.Shows(in none);
        }

        /// <summary>Gives the value of a field for the transfer in hand; the record is not looked at.</summary>
        /// <param name="record">Not used: a transfer is many records.</param>
        /// <param name="field">The place of the field in <see cref="FilterFields"/>.</param>
        /// <returns>The value; <see cref="BusRecordFilter.NoValue"/> when the transfer has none.</returns>
        public long FilterFieldValue(in BusTraceRecord record, int field)
        {
            BusTransferRow? row = _row;
            if (row == null)
            {
                return BusRecordFilter.NoValue;
            }
            switch (field)
            {
                case FieldDevice: return row.Member >= 0 ? row.Member : BusRecordFilter.NoValue;
                case FieldChannel: return row.Channel >= 0 ? row.Channel : BusRecordFilter.NoValue;
                case FieldResult: return !row.IsFinished ? ResultGoing : row.IsFailed ? ResultFailed : row.IsNote ? ResultNote : ResultOk;
                case FieldBytes: return row.Bytes;
                case FieldBlock: return row.Block >= 0 ? row.Block : BusRecordFilter.NoValue;
                default: return BusRecordFilter.NoValue;
            }
        }

        // What text:"words" looks in.
        private string Words(in BusTraceRecord record)
        {
            BusTransferRow? row = _row;
            return row == null ? string.Empty : row.What + " " + row.How + " " + row.Result + " " + row.Cause;
        }
    }
}
