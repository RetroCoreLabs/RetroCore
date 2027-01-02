//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One line of the story of a bus: a transfer in a sentence, several good ones of the same kind told as
    /// one, or a mark the user put in.
    /// </summary>
    public sealed class BusStoryLine
    {
        private BusStoryLine(string busId, BusTransferRow? first, BusTransferRow? last, int count, string text)
        {
            BusId = busId;
            First = first;
            Last = last;
            Count = count;
            Text = text;
        }

        /// <summary>Gets the bus it happened on.</summary>
        public string BusId { get; }

        /// <summary>Gets the transfer, or the first one; null for a mark.</summary>
        public BusTransferRow? First { get; }

        /// <summary>Gets the last transfer; the same as <see cref="First"/> for a single one, null for a mark.</summary>
        public BusTransferRow? Last { get; }

        /// <summary>Gets how many transfers it tells of; 0 for a mark.</summary>
        public int Count { get; }

        /// <summary>Gets the sentence.</summary>
        public string Text { get; }

        /// <summary>Gets why it failed or what is worth a note; empty for none.</summary>
        public string Cause { get; private init; } = string.Empty;

        /// <summary>Gets when it began, in seconds.</summary>
        public string Time { get; private init; } = string.Empty;

        /// <summary>Gets how long it took; <c>going on</c> while it does.</summary>
        public string Took { get; private init; } = string.Empty;

        /// <summary>Gets how many bytes went over, in words; empty for none.</summary>
        public string Bytes { get; private init; } = string.Empty;

        /// <summary>Gets when it began, in the trace's clock.</summary>
        public ulong Start { get; private init; }

        /// <summary>Gets the record number it began with. Numbers go up through all buses of a machine.</summary>
        public long Record { get; private init; }

        /// <summary>Gets whether it is a mark.</summary>
        public bool IsMark => First == null;

        /// <summary>Gets whether something went wrong.</summary>
        public bool IsFailed => Last != null && Last.IsFailed;

        /// <summary>Gets whether it is worth a note and no fault.</summary>
        public bool IsNote => Last != null && Last.IsNote;

        /// <summary>Gets whether it still goes on.</summary>
        public bool IsGoingOn => Last != null && !Last.IsFinished;

        /// <summary>Says whether a transfer is in this line.</summary>
        /// <param name="id">The transfer's number.</param>
        /// <returns>True when it is.</returns>
        public bool Holds(int id) => First != null && id >= First.Id && id <= Last!.Id;

        /// <summary>Says whether two lines look the same.</summary>
        /// <param name="other">The other one.</param>
        /// <returns>True when they do.</returns>
        public bool LooksAs(BusStoryLine other)
        {
            return Count == other.Count && Text == other.Text && Cause == other.Cause && Took == other.Took && Bytes == other.Bytes
                && IsFailed == other.IsFailed && IsNote == other.IsNote && Record == other.Record && Time == other.Time;
        }

        /// <summary>
        /// Tells transfers and marks as a story, oldest first. Good transfers of the same work of one device
        /// after one another become one line; one that failed, or is worth a note, never does.
        /// </summary>
        /// <param name="busId">The bus.</param>
        /// <param name="rows">Its transfers, oldest first.</param>
        /// <param name="marks">Its marks, oldest first.</param>
        /// <param name="filter">Which transfers are told.</param>
        /// <param name="find">Words that must be in the sentence or the cause; empty for all.</param>
        /// <param name="clockHz">The clock of the times.</param>
        /// <param name="into">Emptied, then given the lines.</param>
        public static void Tell(string busId, IReadOnlyList<BusTransferRow> rows, IReadOnlyList<BusTraceMark> marks,
            BusTransferFilter filter, string find, double clockHz, List<BusStoryLine> into)
        {
            Tell(busId, rows, marks, filter, BusTransferShown.Everything, find, clockHz, into);
        }

        /// <summary>Tells the transfers of one bus, through a filter written in words too.</summary>
        /// <param name="busId">The bus.</param>
        /// <param name="rows">Its transfers, oldest first.</param>
        /// <param name="marks">Its marks, oldest first.</param>
        /// <param name="filter">Which transfers are told.</param>
        /// <param name="shown">The filter in words: a transfer it hides is not told, and is not joined to a line.</param>
        /// <param name="find">Words that must be in the sentence or the cause; empty for all.</param>
        /// <param name="clockHz">The clock of the times.</param>
        /// <param name="into">Emptied, then given the lines.</param>
        public static void Tell(string busId, IReadOnlyList<BusTransferRow> rows, IReadOnlyList<BusTraceMark> marks,
            BusTransferFilter filter, BusTransferShown shown, string find, double clockHz, List<BusStoryLine> into)
        {
            into.Clear();
            // A mark belongs to no device and has no result, so a filter that picks transfers leaves the marks out.
            bool showMarks = !filter.ErrorsOnly && filter.Device == BusTransferFilter.Every && filter.Channel == BusTransferFilter.Every && shown.OnlyTakesAway;
            int mark = 0;
            int from = 0;
            while (from < rows.Count)
            {
                BusTransferRow row = rows[from];
                for (; mark < marks.Count && marks[mark].Number < row.FirstRecord; mark++)
                {
                    if (showMarks) AddMark(busId, marks[mark], find, clockHz, into);
                }
                if (!filter.Shows(row) || !shown.Shows(row))
                {
                    from++;
                    continue;
                }
                int to = from;
                // One that still goes on joins at once, so a line does not come and go for each.
                while (to + 1 < rows.Count && CanJoin(rows[to]) && rows[to].IsFinished && CanJoin(rows[to + 1])
                    && rows[to + 1].Member == row.Member && rows[to + 1].Work == row.Work && shown.Shows(rows[to + 1])
                    && (mark >= marks.Count || marks[mark].Number > rows[to + 1].FirstRecord))
                {
                    to++;
                }
                BusStoryLine line = Of(busId, rows, from, to, clockHz);
                if (Contains(line, find)) into.Add(line);
                from = to + 1;
            }
            for (; mark < marks.Count; mark++)
            {
                if (showMarks) AddMark(busId, marks[mark], find, clockHz, into);
            }
        }

        private static bool CanJoin(BusTransferRow row)
        {
            return row.Work.Length > 0 && !row.IsFailed && !row.IsNote;
        }

        private static void AddMark(string busId, in BusTraceMark mark, string find, double clockHz, List<BusStoryLine> into)
        {
            BusStoryLine line = new BusStoryLine(busId, null, null, 0, mark.Text)
            {
                Time = Moment(mark.Time, clockHz),
                Start = mark.Time,
                Record = mark.Number,
            };
            if (Contains(line, find)) into.Add(line);
        }

        private static bool Contains(BusStoryLine line, string find)
        {
            return find.Length == 0 || line.Text.Contains(find, System.StringComparison.OrdinalIgnoreCase)
                || line.Cause.Contains(find, System.StringComparison.OrdinalIgnoreCase);
        }

        private static BusStoryLine Of(string busId, IReadOnlyList<BusTransferRow> rows, int from, int to, double clockHz)
        {
            BusTransferRow first = rows[from];
            BusTransferRow last = rows[to];
            if (from == to)
            {
                return new BusStoryLine(busId, first, last, 1, first.What)
                {
                    Cause = first.IsFailed || first.IsNote ? first.Cause.Length > 0 ? first.Cause : first.Result : string.Empty,
                    Time = Moment(first.Start, clockHz),
                    Took = first.IsFinished ? first.Took : "going on",
                    Bytes = InBytes(first.Bytes),
                    Start = first.Start,
                    Record = first.FirstRecord,
                };
            }

            long bytes = 0;
            long lowest = long.MaxValue;
            long highest = -1;
            for (int i = from; i <= to; i++)
            {
                bytes += rows[i].Bytes;
                if (rows[i].Block < 0) continue;
                if (rows[i].Block < lowest) lowest = rows[i].Block;
                long end = rows[i].Block + (rows[i].Blocks > 0 ? rows[i].Blocks - 1 : 0);
                if (end > highest) highest = end;
            }
            // The sentence begins with the device's name and a colon.
            int colon = last.What.LastIndexOf(": ", System.StringComparison.Ordinal);
            StringBuilder text = new StringBuilder(64);
            text.Append(colon > 0 ? last.What.Substring(0, colon + 2) : string.Empty)
                .Append(first.Work).Append(' ').Append(Number(to - from + 1)).Append(" times");
            if (highest >= 0)
            {
                text.Append(", blocks ").Append(Number(lowest)).Append(" to ").Append(Number(highest));
            }
            return new BusStoryLine(busId, first, last, to - from + 1, text.ToString())
            {
                Time = Moment(first.Start, clockHz),
                Took = last.IsFinished ? BusTraceWriter.Length(last.End > first.Start ? last.End - first.Start : 0, clockHz) : "going on",
                Bytes = InBytes(bytes),
                Start = first.Start,
                Record = first.FirstRecord,
            };
        }

        private static string Moment(ulong time, double clockHz)
        {
            return clockHz > 0 ? (time / clockHz).ToString("0.000", CultureInfo.InvariantCulture) : Number((long)time);
        }

        private static string InBytes(long bytes)
        {
            return bytes == 0 ? string.Empty : Number(bytes) + (bytes == 1 ? " byte" : " bytes");
        }

        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}
