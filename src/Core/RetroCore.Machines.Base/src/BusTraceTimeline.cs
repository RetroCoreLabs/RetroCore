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
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Told that a bus of a <see cref="BusTraceTimeline"/> recorded something the timeline shows. On the machine's
    /// thread, so it must be short.
    /// </summary>
    public delegate void BusTimelineRecorded();

    /// <summary>
    /// One line of a merged bus trace: a bus record, a traced CPU instruction or a marker, with
    /// its record number, time and words.
    /// </summary>
    public readonly struct BusTraceTimelineEntry
    {
        /// <summary>
        /// Builds an entry.
        /// </summary>
        /// <param name="number">
        /// The record number from the machine's order counter.
        /// </param>
        /// <param name="time">
        /// The time stamp, in cycles of the clock the machine declares.
        /// </param>
        /// <param name="busId">
        /// The id of the bus (<c>cpu</c> for the CPU trace); for a marker, the first bus it is on.
        /// </param>
        /// <param name="text">
        /// The event in words, or its stored fields when raw was asked for; for a marker, its text.
        /// </param>
        /// <param name="markerBuses">
        /// For a marker, the ids of every bus it is on, separated by ", "; empty for anything else.
        /// </param>
        public BusTraceTimelineEntry(long number, ulong time, string busId, string text, string markerBuses)
        {
            Number = number;
            Time = time;
            BusId = busId;
            Text = text;
            MarkerBuses = markerBuses;
            Trace = null;
            Record = default;
        }

        /// <summary>
        /// Makes the entry of a bus's record, with the record itself, so a window can offer a filter on what the
        /// record holds.
        /// </summary>
        /// <param name="busId">
        /// The id of the bus.
        /// </param>
        /// <param name="text">
        /// The event in words, or its stored fields when raw was asked for.
        /// </param>
        /// <param name="trace">
        /// The bus's trace.
        /// </param>
        /// <param name="record">
        /// The record.
        /// </param>
        public BusTraceTimelineEntry(string busId, string text, IBusTraceSource trace, in BusTraceRecord record)
        {
            Number = record.Number;
            Time = record.Time;
            BusId = busId;
            Text = text;
            MarkerBuses = string.Empty;
            Trace = trace;
            Record = record;
        }

        /// <summary>
        /// Gets the trace of the bus the record is from; null for a marker and for an entry of the CPU trace.
        /// </summary>
        public IBusTraceSource? Trace { get; }

        /// <summary>
        /// Gets the record itself; only when <see cref="Trace"/> is not null.
        /// </summary>
        public BusTraceRecord Record { get; }

        /// <summary>
        /// Gets the record number.
        /// </summary>
        public long Number { get; }

        /// <summary>
        /// Gets the time stamp, in cycles of the clock the machine declares.
        /// </summary>
        public ulong Time { get; }

        /// <summary>
        /// Gets the bus id (<c>cpu</c> for the CPU trace).
        /// </summary>
        public string BusId { get; }

        /// <summary>
        /// Gets the event in words (or raw fields), or a marker's text.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets, for a marker, the ids of the buses it is on; empty for anything else.
        /// </summary>
        public string MarkerBuses { get; }

        /// <summary>
        /// Gets whether this entry is a marker from <c>bus.mark</c>.
        /// </summary>
        public bool IsMarker => MarkerBuses.Length > 0;

        /// <summary>
        /// Gets whether this entry is a traced CPU instruction.
        /// </summary>
        public bool IsCpu => BusId == BusTraceTimeline.CpuId;
    }

    /// <summary>
    /// Merges the traces of several buses, and the CPU trace, into one list by record number
    /// (section 3.7 of the bus tracing design). Every bus of a machine and the CPU trace take
    /// their numbers from one counter, so the merge is exact. Shared by the <c>bus.dump</c>
    /// command and the Timeline tab of the bus activity window.
    /// </summary>
    /// <remarks>
    /// A marker put on several buses carries one number and comes out once, naming every bus it
    /// is on. Call it on the machine thread or under the emulation engine's lock, as every
    /// reader of a trace. It reads the stores as they are now; build a new one to read again.
    /// </remarks>
    public sealed class BusTraceTimeline
    {
        private readonly List<Stream> _streams = new List<Stream>();
        private BusTimelineRecorded? _tell;

        /// <summary>
        /// The bus id the CPU trace goes by.
        /// </summary>
        public const string CpuId = "cpu";

        /// <summary>
        /// Builds a merge over the buses that can record, and over the CPU trace's numbered ring
        /// entries.
        /// </summary>
        /// <param name="buses">
        /// The buses; one without a trace is left out.
        /// </param>
        /// <param name="cpu">
        /// The CPU whose trace ring joins in, or null to leave the CPU out.
        /// </param>
        public BusTraceTimeline(IReadOnlyList<DebugBusEntry> buses, CpuBase? cpu)
        {
            for (int i = 0; i < buses.Count; i++)
            {
                IBusTraceSource? trace = buses[i].Trace;
                if (trace != null)
                {
                    _streams.Add(new Stream(this, buses[i].Id, trace, trace.Recorder, null));
                    BusTraceRecorder? lines = trace.LineRecorder;
                    if (lines != null)
                    {
                        _streams.Add(new Stream(this, buses[i].Id, trace, lines, null));
                    }
                }
            }
            if (cpu != null && cpu.TraceRingBufferEnabled)
            {
                IReadOnlyList<ExecutionTrace> ring = cpu.GetTraceRingSnapshot();
                List<ExecutionTrace> numbered = new List<ExecutionTrace>(ring.Count);
                for (int i = 0; i < ring.Count; i++)
                {
                    // Only entries numbered from the machine's counter can be put in order.
                    if (ring[i].Order > 0)
                    {
                        numbered.Add(ring[i]);
                    }
                }
                _streams.Add(new Stream(this, CpuId, null, null, numbered));
                CpuEntries = numbered.Count;
            }
        }

        /// <summary>
        /// Gets how many lists the merge reads: the buses with a trace, plus the CPU when it joined.
        /// </summary>
        public int StreamCount => _streams.Count;

        /// <summary>
        /// Gets how many numbered CPU trace entries joined in; 0 when the CPU did not.
        /// </summary>
        public int CpuEntries { get; }

        /// <summary>
        /// Gets the filter for what is shown, as it was given to <see cref="TrySetShown"/>; empty when everything is
        /// shown.
        /// </summary>
        public string ShownText { get; private set; } = string.Empty;

        /// <summary>
        /// Sets a filter for what the timeline gives, in the words each bus hands out
        /// (<see cref="IBusFilterFields"/>): <c>kind:bytes -command:unlisten</c>. It changes nothing in what the
        /// buses record. Markers are always given. With several buses, a bus that does not know a word of the filter
        /// gives nothing, and neither does the CPU trace; the filter is refused only when no bus knows it. A filter
        /// that only takes away (every term with a minus sign) leaves such a bus and the CPU trace as they are: they
        /// have nothing of what is taken away.
        /// </summary>
        /// <param name="text">
        /// The filter; null or empty to give everything again.
        /// </param>
        /// <param name="error">
        /// Why the filter was refused, in plain words; empty when taken.
        /// </param>
        /// <returns>
        /// True when the filter was taken; false leaves the old one.
        /// </returns>
        public bool TrySetShown(string? text, out string error)
        {
            error = string.Empty;
            string trimmed = text == null ? string.Empty : text.Trim();
            int n = _streams.Count;
            BusRecordFilter?[] filters = new BusRecordFilter?[n];
            bool[] hidden = new bool[n];
            if (trimmed.Length > 0)
            {
                bool onlyTakesAway = OnlyTakesAway(trimmed);
                int fits = 0;
                string firstError = "There is no bus to filter.";
                bool hasError = false;
                for (int b = 0; b < n; b++)
                {
                    IBusTraceSource? trace = _streams[b].Trace;
                    if (trace == null)
                    {
                        hidden[b] = !onlyTakesAway;   // the CPU trace has no filter words
                        continue;
                    }
                    string why;
                    bool taken;
                    if (trace is IBusFilterFields fields)
                    {
                        taken = BusRecordFilter.TryCompile(trimmed, fields, trace.DescribeRecord, out filters[b], out why);
                    }
                    else
                    {
                        taken = false;
                        why = "The " + trace.Name + " bus has no filter words.";
                    }
                    if (taken)
                    {
                        fits++;
                    }
                    else
                    {
                        hidden[b] = !onlyTakesAway;
                        if (!hasError)
                        {
                            hasError = true;
                            firstError = why;
                        }
                    }
                }
                if (fits == 0)
                {
                    error = firstError;
                    return false;
                }
            }
            for (int b = 0; b < n; b++)
            {
                BusRecordFilter? filter = filters[b];
                _streams[b].Shown = filter != null && !filter.IsEmpty ? filter : null;
                _streams[b].Hidden = hidden[b];
            }
            ShownText = trimmed;
            return true;
        }

        /// <summary>
        /// Gives the number of the newest record or CPU trace entry kept, shown or not.
        /// </summary>
        /// <returns>
        /// The number; 0 when nothing is kept.
        /// </returns>
        public long NewestNumber()
        {
            long newest = 0;
            for (int b = 0; b < _streams.Count; b++)
            {
                Stream stream = _streams[b];
                int count = stream.Count;
                if (count > 0)
                {
                    newest = System.Math.Max(newest, stream.NumberAt(count - 1));
                }
            }
            return newest;
        }

        /// <summary>
        /// Names who is told each time a bus of this timeline records something the timeline shows, so a reader can
        /// wait for news instead of asking again and again. The CPU trace tells nothing.
        /// </summary>
        /// <param name="tell">
        /// Whom to tell, on the machine's thread; null to stop telling.
        /// </param>
        public void TellWhenRecorded(BusTimelineRecorded? tell)
        {
            bool was = _tell != null;
            _tell = tell;
            if (was == (tell != null))
            {
                return;
            }
            for (int b = 0; b < _streams.Count; b++)
            {
                Stream stream = _streams[b];
                if (stream.Recorder == null)
                {
                    continue;
                }
                if (tell != null)
                {
                    stream.Recorder.Recorded += stream.Handler;
                }
                else
                {
                    stream.Recorder.Recorded -= stream.Handler;
                }
            }
        }

        /// <summary>
        /// Counts the merged entries from a record number on.
        /// </summary>
        /// <param name="since">
        /// The first record number wanted; 0 for all.
        /// </param>
        /// <returns>
        /// How many entries the merged list has from there on.
        /// </returns>
        public int Count(long since)
        {
            return Walk(since, false, 0, 0, null);
        }

        /// <summary>
        /// Reads merged entries.
        /// </summary>
        /// <param name="since">
        /// The first record number wanted; 0 for all.
        /// </param>
        /// <param name="raw">
        /// True for each record's stored fields instead of the bus's words.
        /// </param>
        /// <param name="skip">
        /// How many entries (from <paramref name="since"/> on) to pass over first.
        /// </param>
        /// <param name="take">
        /// How many entries to read.
        /// </param>
        /// <param name="into">
        /// The list the entries are added to.
        /// </param>
        public void Read(long since, bool raw, int skip, int take, List<BusTraceTimelineEntry> into)
        {
            Walk(since, raw, skip, take, into);
        }

        /// <summary>
        /// Reads the newest merged entries, without going through the older ones.
        /// </summary>
        /// <param name="take">
        /// How many entries to read at most.
        /// </param>
        /// <param name="into">
        /// The list the entries are added to, oldest first.
        /// </param>
        public void ReadNewest(int take, List<BusTraceTimelineEntry> into)
        {
            int n = _streams.Count;
            for (int b = 0; b < n; b++)
            {
                _streams[b].Next = _streams[b].Count;
            }
            // Backwards from the end of every list, to the record number the wanted part begins with. Only what
            // the filter shows counts.
            long since = 0;
            int found = 0;
            while (found < take)
            {
                long highest = 0;
                for (int b = 0; b < n; b++)
                {
                    Stream s = _streams[b];
                    if (s.Next > 0)
                    {
                        highest = System.Math.Max(highest, s.NumberAt(s.Next - 1));
                    }
                }
                if (highest <= 0)
                {
                    break;
                }
                // A marker that is on several buses has one number and counts once.
                bool shown = false;
                for (int b = 0; b < n; b++)
                {
                    Stream s = _streams[b];
                    if (s.Next > 0 && s.NumberAt(s.Next - 1) == highest)
                    {
                        s.Next--;
                        shown |= s.Shows(s.Next);
                    }
                }
                if (shown)
                {
                    since = highest;
                    found++;
                }
            }
            if (since > 0)
            {
                Walk(since, false, 0, take, into);
            }
        }

        /// <summary>
        /// Writes a bus record's stored fields: kind, address, value and member, numbers in hex.
        /// </summary>
        /// <param name="line">
        /// Where to write.
        /// </param>
        /// <param name="record">
        /// The record.
        /// </param>
        public static void AppendRaw(StringBuilder line, in BusTraceRecord record)
        {
            line.Append("kind=").Append(record.Kind.ToString())
                .Append(" addr=").Append(record.Address.ToString("X", CultureInfo.InvariantCulture))
                .Append("h value=").Append(record.Value.ToString("X", CultureInfo.InvariantCulture))
                .Append("h member=").Append(record.Member.ToString(CultureInfo.InvariantCulture));
            if (record.Chip > 0) line.Append(" chip=").Append(record.Chip.ToString(CultureInfo.InvariantCulture));
        }

        // Whether every term of a filter has a minus sign.
        private static bool OnlyTakesAway(string text)
        {
            List<BusTraceFilterTerm> terms = new List<BusTraceFilterTerm>();
            if (!BusTraceFilterText.TryParseShown(text, terms, out _) || terms.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < terms.Count; i++)
            {
                if (!terms[i].TakesAway)
                {
                    return false;
                }
            }
            return true;
        }

        // Walks the lists in order of record number from 'since' on, adds the entries from 'skip'
        // on, 'take' of them, to 'into' when given; without it, returns how many entries there are.
        private int Walk(long since, bool raw, int skip, int take, List<BusTraceTimelineEntry>? into)
        {
            int n = _streams.Count;
            for (int b = 0; b < n; b++)
            {
                Stream s = _streams[b];
                s.Next = s.FirstFrom(since);
            }
            StringBuilder text = new StringBuilder(96);
            StringBuilder on = new StringBuilder();
            int index = 0;
            while (true)
            {
                // The list whose next entry has the lowest number.
                int pick = -1;
                long lowest = long.MaxValue;
                for (int b = 0; b < n; b++)
                {
                    Stream s = _streams[b];
                    if (s.Next < s.Count)
                    {
                        long number = s.NumberAt(s.Next);
                        if (number < lowest)
                        {
                            lowest = number;
                            pick = b;
                        }
                    }
                }
                if (pick < 0)
                {
                    return index;
                }

                Stream from = _streams[pick];
                int at = from.Next;
                from.Next++;
                if (!from.Shows(at))
                {
                    continue;   // the filter for what is shown leaves it out
                }
                bool keep = into != null && index >= skip && index < skip + take;

                if (from.Cpu != null)
                {
                    if (keep)
                    {
                        ExecutionTrace entry = from.Cpu[at];
                        string words = raw
                            ? "pc=" + entry.Pc.ToString("X", CultureInfo.InvariantCulture) + "h op=" + entry.OpCode.ToString("X", CultureInfo.InvariantCulture) + "h"
                            : entry.Text;
                        into!.Add(new BusTraceTimelineEntry(entry.Order, (ulong)entry.Cycles, from.Id, words, string.Empty));
                    }
                }
                else
                {
                    BusTraceRecorder recorder = from.Recorder!;
                    BusTraceRecord record = recorder.Get(at);
                    if (record.IsMarker)
                    {
                        // The same marker on the other buses: take it there too, so it comes out once.
                        on.Clear();
                        on.Append(from.Id);
                        for (int b = 0; b < n; b++)
                        {
                            Stream other = _streams[b];
                            if (b != pick && other.Recorder != null && other.Next < other.Count)
                            {
                                BusTraceRecord twin = other.Recorder.Get(other.Next);
                                if (twin.IsMarker && twin.Number == record.Number)
                                {
                                    other.Next++;
                                    on.Append(", ").Append(other.Id);
                                }
                            }
                        }
                        if (keep)
                        {
                            into!.Add(new BusTraceTimelineEntry(record.Number, record.Time, from.Id, recorder.MarkerText(in record), on.ToString()));
                        }
                    }
                    else if (keep)
                    {
                        text.Clear();
                        if (raw)
                        {
                            AppendRaw(text, in record);
                        }
                        else
                        {
                            text.Append(from.Trace!.DescribeRecord(in record));
                        }
                        into!.Add(new BusTraceTimelineEntry(from.Id, text.ToString(), from.Trace!, in record));
                    }
                }
                index++;
                if (into != null && index >= skip + take)
                {
                    return index;   // all that was asked for is read; only Count needs the rest
                }
            }
        }

        // One list the merge walks: a bus's trace, or the CPU trace's numbered entries.
        private sealed class Stream
        {
            private readonly BusTraceTimeline _owner;

            public Stream(BusTraceTimeline owner, string id, IBusTraceSource? trace, BusTraceRecorder? recorder, List<ExecutionTrace>? cpu)
            {
                _owner = owner;
                Handler = OnRecorded;
                Id = id;
                Trace = trace;
                Recorder = recorder;
                Cpu = cpu;
            }

            public string Id { get; }

            public IBusTraceSource? Trace { get; }

            // The store this list reads: the bus's own, or its store for line changes.
            public BusTraceRecorder? Recorder { get; }

            public List<ExecutionTrace>? Cpu { get; }

            // The next entry to take.
            public int Next { get; set; }

            // The filter for what is shown of this list; null shows everything.
            public BusRecordFilter? Shown { get; set; }

            // True when the filter for what is shown does not fit this bus: only its markers are shown.
            public bool Hidden { get; set; }

            // What the list's store calls for each record, while somebody waits for news.
            public BusTraceRecorded Handler { get; }

            // Whether the filter for what is shown lets this entry through. A marker always is.
            public bool Shows(int index)
            {
                if (Cpu != null)
                {
                    return !Hidden;
                }
                BusTraceRecord record = Recorder!.Get(index);
                return Shows(in record);
            }

            private bool Shows(in BusTraceRecord record)
            {
                if (record.IsMarker)
                {
                    return true;
                }
                BusRecordFilter? shown = Shown;
                return !Hidden && (shown == null || shown.Shows(in record));
            }

            private void OnRecorded(in BusTraceRecord record)
            {
                if (Shows(in record))
                {
                    _owner._tell?.Invoke();
                }
            }

            public int Count => Cpu != null ? Cpu.Count : Recorder!.Count;

            public long NumberAt(int index) => Cpu != null ? Cpu[index].Order : Recorder!.Get(index).Number;

            // The first entry with this number or a later one. The numbers only grow, so it is found
            // by halving.
            public int FirstFrom(long number)
            {
                int low = 0;
                int high = Count;
                while (low < high)
                {
                    int middle = low + ((high - low) / 2);
                    if (NumberAt(middle) < number)
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle;
                    }
                }
                return low;
            }
        }
    }
}
