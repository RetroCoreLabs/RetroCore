//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
using System;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// What a bus needs to tell its traffic as transfers: the store, the numbers of the records, and the
    /// events somebody can wait for. A bus that reads its own traffic has one of these beside its trace.
    /// </summary>
    /// <remarks>
    /// A bus tells this of the end of a transfer before it makes the record that ended it, so that whoever
    /// waits for the end finds it when that record comes.
    /// </remarks>
    public sealed class BusTransferBook
    {
        private readonly IBusTraceSource _trace;
        private readonly IBusTransferWords _words;
        private readonly BusTransferStore _store = new BusTransferStore();
        private int _clearsSeen;
        private int _ended;
        private long _endedAt;

        /// <summary>The help for the events of a bus that has transfers.</summary>
        public const string EventHelp =
            "transfer-end  error  device:<number>  text:\"words of the transfer or the record\"; all that are given must fit. Example: error device:3";

        /// <summary>Builds a book for a bus.</summary>
        /// <param name="trace">The bus's trace.</param>
        /// <param name="words">The words of the bus.</param>
        public BusTransferBook(IBusTraceSource trace, IBusTransferWords words)
        {
            _trace = trace ?? throw new ArgumentNullException(nameof(trace));
            _words = words ?? throw new ArgumentNullException(nameof(words));
        }

        /// <summary>Gets the store.</summary>
        public BusTransferStore Store => _store;

        /// <summary>Gets the number the next record on this bus will have.</summary>
        public long NextRecord
        {
            get
            {
                BusTraceRecorder recorder = _trace.Recorder;
                BusTraceOrder? order = recorder.Order;
                return (order != null ? order.Last : recorder.Offered) + 1;
            }
        }

        /// <summary>
        /// Empties the store when the trace was cleared since the last call. Call it before every change and
        /// before reading.
        /// </summary>
        /// <returns>True when it was emptied, and what the bus remembered of transfers that go on is void.</returns>
        public bool FollowClear()
        {
            int clears = _trace.Recorder.ClearCount;
            if (clears == _clearsSeen)
            {
                return false;
            }
            _clearsSeen = clears;
            _store.Clear();
            _ended = 0;
            return true;
        }

        /// <summary>Ends a transfer.</summary>
        /// <param name="id">Its number.</param>
        /// <param name="result">How it ended, as the bus numbers it.</param>
        /// <param name="state">Whether that is a problem.</param>
        /// <param name="record">The number of the record that ends it.</param>
        /// <param name="time">The time of that record.</param>
        public void Close(int id, int result, BusTransferState state, long record, ulong time)
        {
            _store.Close(id, result, state, record, time);
            _ended = id;
            _endedAt = record;
        }

        /// <summary>Says that a transfer that ended earlier is now known to be a problem, or not to be one.</summary>
        /// <param name="id">Its number.</param>
        /// <param name="cause">Why, as the bus numbers it.</param>
        /// <param name="state">Whether it is a problem.</param>
        /// <param name="record">The number of the record that told it.</param>
        public void Explain(int id, int cause, BusTransferState state, long record)
        {
            ref BusTransferHead head = ref _store.Head(id);
            head.Cause = cause;
            head.State = state;
            head.Version++;
            _ended = id;
            _endedAt = record;
        }

        /// <summary>Gives the transfers in words, oldest first.</summary>
        /// <returns>The transfers.</returns>
        public IReadOnlyList<BusTransfer> Read()
        {
            FollowClear();
            return _store.Read(_words);
        }

        /// <summary>Checks one term of an event.</summary>
        /// <param name="term">The term.</param>
        /// <param name="error">Why it was refused; empty when taken.</param>
        /// <returns>True when it is an event of this bus.</returns>
        public static bool CheckEventTerm(in BusTraceFilterTerm term, out string error)
        {
            error = string.Empty;
            switch (term.Key)
            {
                case "transfer-end":
                case "error":
                    if (term.Values.Length == 0) return true;
                    error = "'" + term.Key + "' takes no value.";
                    return false;
                case "device":
                    for (int i = 0; i < term.Values.Length; i++)
                    {
                        if (!int.TryParse(term.Values[i], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                        {
                            error = "'" + term.Values[i] + "' is not the number of a device.";
                            return false;
                        }
                    }
                    if (term.Values.Length > 0) return true;
                    error = "'device' needs a number, e.g. device:3.";
                    return false;
                case "text":
                    if (term.Values.Length > 0) return true;
                    error = "'text' needs words, e.g. text:\"READ\".";
                    return false;
                default:
                    error = "'" + term.Key + "' is not an event of this bus.";
                    return false;
            }
        }

        /// <summary>Says whether a record that was just made is the event.</summary>
        /// <param name="terms">The event.</param>
        /// <param name="record">The record.</param>
        /// <returns>True when every term fits.</returns>
        public bool EventMatches(IReadOnlyList<BusTraceFilterTerm> terms, in BusTraceRecord record)
        {
            bool ended = HasEnded(in record);
            for (int i = 0; i < terms.Count; i++)
            {
                BusTraceFilterTerm term = terms[i];
                bool fits;
                if (term.Key == "text")
                {
                    fits = Contains(_trace.DescribeRecord(in record), term.Values) || (ended && Contains(InWords(), term.Values));
                }
                else
                {
                    if (!ended) return false;
                    fits = term.Key == "transfer-end"
                        || (term.Key == "error" && _store.Head(_ended).State == BusTransferState.Problem)
                        || (term.Key == "device" && IsOneOf(_store.Head(_ended).Member, term.Values));
                }
                if (!fits) return false;
            }
            return true;
        }

        /// <summary>Puts a record that was just made into words as an event.</summary>
        /// <param name="record">The record.</param>
        /// <returns>The transfer that ended with it, or the record.</returns>
        public string DescribeEvent(in BusTraceRecord record)
        {
            return HasEnded(in record) ? InWords() : _trace.DescribeRecord(in record);
        }

        private bool HasEnded(in BusTraceRecord record)
        {
            return _ended != 0 && record.Number == _endedAt && _store.Has(_ended);
        }

        private string InWords()
        {
            IReadOnlyList<BusTransfer> all = Read();
            BusTransfer transfer = all[_ended - _store.First];
            return "transfer " + transfer.Id.ToString(CultureInfo.InvariantCulture) + ", " + transfer.What + ": "
                + (transfer.IsFailed ? "ERROR, " : string.Empty) + transfer.Result;
        }

        private static bool Contains(string words, string[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (words.Contains(values[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool IsOneOf(int member, string[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (int.Parse(values[i], CultureInfo.InvariantCulture) == member) return true;
            }
            return false;
        }
    }
}
