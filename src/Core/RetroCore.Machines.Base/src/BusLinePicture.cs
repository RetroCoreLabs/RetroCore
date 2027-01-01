//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// The lines of a bus during one transfer, copied out of its trace: when each was low and who
    /// pulled it, with the bytes and the marks of the same time. A window draws it; it holds no
    /// reference to the trace, so it can be drawn without the machine's lock.
    /// </summary>
    public sealed class BusLinePicture
    {
        /// <summary>The most line changes one picture holds; the rest is reached by moving on.</summary>
        public const int MostChanges = 3000;

        // How far around the transfer's records the lines are looked at: a byte is about 30 changes, and
        // the lines are let go within a few after the last byte.
        private const int MostBefore = 200;
        private const int MostAfter = 12;

        private readonly List<BusLineSpan> _spans = new List<BusLineSpan>();
        private readonly List<BusByteMark> _bytes = new List<BusByteMark>();
        private readonly List<ulong> _markTimes = new List<ulong>();
        private readonly List<string> _markTexts = new List<string>();
        private readonly List<ulong> _moments = new List<ulong>();
        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();

        private BusLinePicture()
        {
        }

        /// <summary>Gets the names of the lines.</summary>
        public IReadOnlyList<string> LineNames { get; private set; } = System.Array.Empty<string>();

        /// <summary>Gets the stretches in which a line was low, in the order they ended.</summary>
        public IReadOnlyList<BusLineSpan> Spans => _spans;

        /// <summary>Gets the bytes, in order.</summary>
        public IReadOnlyList<BusByteMark> Bytes => _bytes;

        /// <summary>Gets the times of the marks the user made.</summary>
        public IReadOnlyList<ulong> MarkTimes => _markTimes;

        /// <summary>Gets the words of those marks.</summary>
        public IReadOnlyList<string> MarkTexts => _markTexts;

        /// <summary>Gets every moment something happened, in order, for folding the quiet times.</summary>
        public IReadOnlyList<ulong> Moments => _moments;

        /// <summary>Gets when the picture starts.</summary>
        public ulong Start { get; private set; }

        /// <summary>Gets when it ends.</summary>
        public ulong End { get; private set; }

        /// <summary>Gets how many line changes of the whole transfer are kept.</summary>
        public int ChangesInAll { get; private set; }

        /// <summary>Gets which of them is the first in the picture.</summary>
        public int FirstChange { get; private set; }

        /// <summary>
        /// Gets whether line changes from the start of the transfer are gone because the store was full.
        /// </summary>
        public bool StartIsLost { get; private set; }

        /// <summary>
        /// Copies the lines of one transfer out of a trace. Call from the machine thread or under the
        /// emulation engine's lock.
        /// </summary>
        /// <param name="trace">The trace.</param>
        /// <param name="lines">The same bus, for reading its line records.</param>
        /// <param name="transfer">The transfer.</param>
        /// <param name="first">The line change to start with, counted in the transfer from 0.</param>
        /// <returns>The picture.</returns>
        public static BusLinePicture Read(IBusTraceSource trace, IBusLineSource lines, BusTransfer transfer, int first)
        {
            BusLinePicture picture = new BusLinePicture { LineNames = lines.LineNames };
            BusTraceRecorder store = trace.LineRecorder ?? trace.Recorder;
            int begin = store.FirstAtOrAfter(transfer.FirstRecord);
            int end = store.FirstAtOrAfter(transfer.LastRecord + 1);
            if (end > begin)
            {
                // With no change of its own kept, the changes beside it belong to others.
                end = LetGo(store, lines, end);
                begin = CallBefore(store, lines, begin);
            }
            picture.ChangesInAll = end - begin;
            picture.FirstChange = System.Math.Clamp(first, 0, System.Math.Max(0, picture.ChangesInAll - 1));
            picture.StartIsLost = begin == 0 && store.Count > 0 && store.Lost > 0
                && store.Mode == BusTraceFullMode.KeepNewest && store.Get(0).Number > transfer.FirstRecord;

            int at = begin + picture.FirstChange;
            int stop = System.Math.Min(end, at + MostChanges);
            picture.Start = transfer.Start;
            picture.End = transfer.End;
            long firstNumber = transfer.FirstRecord;
            long lastNumber = transfer.LastRecord;
            if (begin < end)
            {
                BusTraceRecord firstShown = store.Get(at);
                BusTraceRecord lastShown = store.Get(stop < end ? stop : end - 1);
                if (picture.FirstChange > 0 || picture.StartIsLost || firstShown.Number < firstNumber)
                {
                    picture.Start = firstShown.Time;
                    firstNumber = firstShown.Number;
                }
                if (stop < end || lastShown.Number > lastNumber)
                {
                    picture.End = lastShown.Time;
                    lastNumber = lastShown.Number;
                }
            }
            picture.AddSpans(store, lines, begin, at, stop);
            picture.AddBytes(trace, lines, firstNumber, lastNumber);
            picture._moments.Sort();
            picture.ReadNames(trace as IBusTransferSource);
            return picture;
        }

        /// <summary>Gives a member's name.</summary>
        /// <param name="member">The member, as in <see cref="BusLineSpan.Holders"/>; -1 for the computer.</param>
        /// <returns>The name, or that it is not known.</returns>
        public string NameOf(int member) => _names.TryGetValue(member, out string? name) ? name : "not known who";

        /// <summary>Gives the names of all who pull a line in one stretch.</summary>
        /// <param name="span">The stretch.</param>
        /// <returns>The names, with "and" between.</returns>
        public string NamesOf(in BusLineSpan span)
        {
            if (span.Holders == 0)
            {
                return NameOf(span.FirstHolder);
            }
            StringBuilder names = new StringBuilder();
            for (ulong left = span.Holders; left != 0; left &= left - 1)
            {
                names.Append(names.Length > 0 ? " and " : string.Empty).Append(NameOf(System.Numerics.BitOperations.TrailingZeroCount(left) - 1));
            }
            return names.ToString();
        }

        /// <summary>Says how every line was at a moment: <c>ATN low (computer), CLK high</c>.</summary>
        /// <param name="moment">The moment.</param>
        /// <returns>The words.</returns>
        public string Describe(ulong moment)
        {
            StringBuilder words = new StringBuilder();
            for (int line = 0; line < LineNames.Count; line++)
            {
                words.Append(words.Length > 0 ? ", " : string.Empty).Append(LineNames[line]).Append(' ');
                bool low = false;
                for (int i = 0; i < _spans.Count && !low; i++)
                {
                    BusLineSpan span = _spans[i];
                    if (span.Line == line && span.Start <= moment && moment < span.End)
                    {
                        low = true;
                        words.Append("low (").Append(NamesOf(in span)).Append(')');
                    }
                }
                if (!low)
                {
                    words.Append("high");
                }
            }
            return words.ToString();
        }

        // Follows who holds each line from the start of the stretch, so the picture is right also when
        // it starts further on; only what is inside the picture is kept.
        private void AddSpans(BusTraceRecorder store, IBusLineSource lines, int begin, int at, int stop)
        {
            int count = LineNames.Count;
            ulong[] holders = new ulong[count];
            ulong[] since = new ulong[count];
            bool[] low = new bool[count];
            bool started = false;
            for (int i = begin; i < stop; i++)
            {
                BusTraceRecord record = store.Get(i);
                if (!lines.TryReadChange(in record, out BusLineChange change))
                {
                    continue;
                }
                if (!started)
                {
                    // Every line as it was before the first change; who held it then is not known.
                    started = true;
                    for (int line = 0; line < count; line++)
                    {
                        low[line] = line == change.Line ? !change.Pulls : (change.LinesLow & (1u << line)) != 0;
                        since[line] = Start;
                    }
                }
                ulong time = record.Time;
                int changed = change.Line;
                ulong bit = change.Member >= -1 && change.Member < 63 ? 1UL << (change.Member + 1) : 0;
                ulong now = change.Pulls ? holders[changed] | bit : holders[changed] & ~bit;
                bool lowNow = (change.LinesLow & (1u << changed)) != 0;
                if (now != holders[changed] || lowNow != low[changed])
                {
                    AddSpan(changed, since[changed], time, holders[changed], low[changed]);
                    holders[changed] = now;
                    low[changed] = lowNow;
                    since[changed] = time;
                }
                if (i >= at)
                {
                    _moments.Add(time);
                }
            }
            for (int line = 0; line < count && started; line++)
            {
                AddSpan(line, since[line], End, holders[line], low[line]);
            }
        }

        private void AddSpan(int line, ulong start, ulong end, ulong holders, bool low)
        {
            if (low && end > Start && end > start)
            {
                _spans.Add(new BusLineSpan(line, System.Math.Max(start, Start), end, holders));
            }
        }

        private void AddBytes(IBusTraceSource trace, IBusLineSource lines, long firstNumber, long lastNumber)
        {
            BusTraceRecorder store = trace.Recorder;
            int count = store.Count;
            for (int i = store.FirstAtOrAfter(firstNumber); i < count && _bytes.Count < MostChanges; i++)
            {
                BusTraceRecord record = store.Get(i);
                if (record.Number > lastNumber)
                {
                    return;
                }
                if (record.IsMarker)
                {
                    _markTimes.Add(record.Time);
                    _markTexts.Add(store.MarkerText(in record));
                    _moments.Add(record.Time);
                }
                else if (lines.TryReadByte(in record, out BusByteMark mark))
                {
                    _bytes.Add(mark);
                    _moments.Add(record.Time);
                }
            }
        }

        // The first change of the call the transfer starts with.
        private static int CallBefore(BusTraceRecorder store, IBusLineSource lines, int begin)
        {
            for (int i = begin - 1; i >= 0 && i >= begin - MostBefore && lines.CallLine >= 0; i--)
            {
                BusTraceRecord record = store.Get(i);
                if (lines.TryReadChange(in record, out BusLineChange change) && change.Line == lines.CallLine)
                {
                    return change.Pulls ? i : begin;
                }
            }
            return begin;
        }

        // Past the changes with which the lines are let go after the last byte, up to the next call.
        private static int LetGo(BusTraceRecorder store, IBusLineSource lines, int end)
        {
            if (lines.CallLine < 0)
            {
                return end;
            }
            int last = System.Math.Min(store.Count, end + MostAfter);
            for (; end < last; end++)
            {
                BusTraceRecord record = store.Get(end);
                if (lines.TryReadChange(in record, out BusLineChange change) && change.Pulls && change.Line == lines.CallLine)
                {
                    break;
                }
            }
            return end;
        }

        private void ReadNames(IBusTransferSource? source)
        {
            if (source == null)
            {
                return;
            }
            ulong seen = 0;
            for (int i = 0; i < _spans.Count; i++)
            {
                seen |= _spans[i].Holders;
            }
            for (; seen != 0; seen &= seen - 1)
            {
                int member = System.Numerics.BitOperations.TrailingZeroCount(seen) - 1;
                _names[member] = source.MemberName(member);
            }
        }
    }
}
