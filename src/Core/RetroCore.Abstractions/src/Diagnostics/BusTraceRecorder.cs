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
    /// <summary>Told of a record the moment it is made, on the machine's thread.</summary>
    /// <param name="record">The record.</param>
    public delegate void BusTraceRecorded(in BusTraceRecord record);

    /// <summary>
    /// Reads the time stamp put on each recorded bus event, for example the CPU's cycle count.
    /// </summary>
    /// <returns>
    /// The time, in whatever unit the machine counts (CPU cycles on the PC/AT).
    /// </returns>
    public delegate ulong BusTraceClock();

    /// <summary>
    /// What a <see cref="BusTraceRecorder"/> does when it is full.
    /// </summary>
    public enum BusTraceFullMode
    {
        /// <summary>
        /// Keep the first records and refuse the rest, counting them as lost. The default
        /// (decision O2 of the bus tracing design): the start of what happened is never lost.
        /// </summary>
        KeepFirst,

        /// <summary>
        /// Keep the newest records, throwing the oldest away and counting them as lost. For "what
        /// happened just before it went wrong".
        /// </summary>
        KeepNewest,
    }

    /// <summary>
    /// The one order counter of a machine: every record on every bus of that machine takes the
    /// next number from it, so the traces of several buses merge into one list by number alone
    /// (section 3.7 of the bus tracing design).
    /// </summary>
    /// <remarks>
    /// The machine runs on one thread (a house rule), so the counter needs no lock, and two
    /// records can never take the same number or come out in the wrong order. The machine's bus
    /// list owns one and hands it to every trace it registers, the way it hands out the clock.
    /// The counter never goes back: clearing a trace does not reset it.
    /// </remarks>
    public sealed class BusTraceOrder
    {
        private long _last;

        /// <summary>
        /// Gets the last number handed out; 0 before the first.
        /// </summary>
        public long Last => _last;

        /// <summary>
        /// Hands out the next number, from 1.
        /// </summary>
        /// <returns>
        /// The number.
        /// </returns>
        public long Next()
        {
            return ++_last;
        }
    }

    /// <summary>
    /// One recorded bus event, raw: what is said about it in words is worked out only when the
    /// trace is read (decision O4 of the bus tracing design), by the bus's
    /// <see cref="IBusTraceSource.DescribeRecord"/>.
    /// </summary>
    public readonly struct BusTraceRecord
    {
        /// <summary>
        /// Builds a record.
        /// </summary>
        /// <param name="number">
        /// The event's order number: from the machine's <see cref="BusTraceOrder"/> when the
        /// recorder has one, otherwise the recorder's own count from 1. Lost events take a number
        /// too.
        /// </param>
        /// <param name="time">
        /// The time stamp.
        /// </param>
        /// <param name="address">
        /// Where on the bus: a port, a line, a channel; what it means is the bus's business.
        /// </param>
        /// <param name="value">
        /// The value carried: a data byte, a line level.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="member">
        /// Which device did it, as a number the bus gives meaning to (a slot on the ISA bus).
        /// </param>
        /// <param name="chip">
        /// On a memory bus the number of the chip that made the access by itself, 0 for the processor.
        /// </param>
        public BusTraceRecord(long number, ulong time, uint address, uint value, BusActivityKind kind, int member, int chip = 0)
        {
            Chip = chip;
            Number = number;
            Time = time;
            Address = address;
            Value = value;
            Kind = kind;
            Member = member;
        }

        /// <summary>
        /// Gets the event's order number. On a machine every bus takes its numbers from one
        /// counter (<see cref="BusTraceRecorder.Order"/>), so the number orders records across
        /// buses, and a gap on one bus is either another bus's record or a lost event. A recorder
        /// with no order counter numbers its own events from 1. Lost events take numbers too.
        /// </summary>
        public long Number { get; }

        /// <summary>
        /// Gets the time stamp.
        /// </summary>
        public ulong Time { get; }

        /// <summary>
        /// Gets where on the bus the event happened.
        /// </summary>
        public uint Address { get; }

        /// <summary>
        /// Gets the value carried.
        /// </summary>
        public uint Value { get; }

        /// <summary>
        /// Gets what happened.
        /// </summary>
        public BusActivityKind Kind { get; }

        /// <summary>
        /// Gets which device did it.
        /// </summary>
        public int Member { get; }

        /// <summary>
        /// Gets the number of the chip that made the access on a memory bus; 0 for the processor and on every other bus.
        /// </summary>
        public int Chip { get; }

        /// <summary>
        /// Gets whether this is a marker the user put in (<c>bus.mark</c>), not bus activity. A
        /// marker has the kind <see cref="BusActivityKind.None"/>, and its text is read with
        /// <see cref="BusTraceRecorder.MarkerText"/>.
        /// </summary>
        public bool IsMarker => Kind == BusActivityKind.None;
    }

    /// <summary>
    /// The store a bus trace records into: a fixed number of records, which keeps the first ones
    /// or the newest ones when it is full, and counts what it lost.
    /// </summary>
    /// <remarks>
    /// <para>Single-threaded, like the machine it records: it is written on the machine thread and
    /// read, cleared and resized from the machine thread too. The CLI and MCP commands run there
    /// (they are marked as needing the machine thread), and the bus activity window goes through
    /// the emulation engine's lock.</para>
    /// <para>Nothing here allocates once the store is built, so recording never makes garbage.</para>
    /// </remarks>
    public sealed class BusTraceRecorder
    {
        private readonly List<string> _markerTexts = new List<string>();   // marker texts, by the marker record's Value
        private readonly List<BusTraceMark> _marks = new List<BusTraceMark>();
        private BusTraceRecord[]? _records;  // made on the first record, so a trace that never records costs no store
        private int _capacity;
        private long _written;      // records stored since the last clear, counting overwritten ones
        private long _number;       // events offered since the last clear, lost ones too
        private long _lost;

        /// <summary>
        /// Records kept unless asked otherwise: 64K, as the bus tracing design gives for a window.
        /// </summary>
        public const int DefaultCapacity = 65536;

        /// <summary>
        /// The largest store allowed: 16M records of 32 bytes, 512 MB.
        /// </summary>
        public const int MaxCapacity = 16 * 1024 * 1024;

        /// <summary>
        /// Builds a store.
        /// </summary>
        /// <param name="capacity">
        /// How many records it holds, 1 to <see cref="MaxCapacity"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the capacity is out of range.
        /// </exception>
        public BusTraceRecorder(int capacity = DefaultCapacity)
        {
            CheckCapacity(capacity);
            _capacity = capacity;
        }

        /// <summary>
        /// Gets how many records the store holds.
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// Gets or sets the machine's order counter the records take their numbers from; null
        /// numbers the records of this recorder alone, from 1. The machine's bus list sets it when
        /// the bus is registered.
        /// </summary>
        public BusTraceOrder? Order { get; set; }

        /// <summary>
        /// Gets or sets what happens when the store is full.
        /// </summary>
        public BusTraceFullMode Mode { get; set; } = BusTraceFullMode.KeepFirst;

        /// <summary>
        /// Gets or sets who is told of every record as it is made, on the machine's thread, also when
        /// the store is full and refuses it; null for nobody. Someone waiting for an event on the bus
        /// adds itself here (<see cref="BusTraceWatch"/>).
        /// </summary>
        public BusTraceRecorded? Recorded { get; set; }

        /// <summary>
        /// Gets how many times the store was cleared, so that a reader who keeps its own tally of the
        /// records knows when to start again.
        /// </summary>
        public int ClearCount { get; private set; }

        /// <summary>
        /// Gets how many records are kept now.
        /// </summary>
        public int Count => _written < _capacity ? (int)_written : _capacity;

        /// <summary>
        /// Gets how many events were lost since the last clear: refused when keeping the first,
        /// overwritten when keeping the newest.
        /// </summary>
        public long Lost => _lost;

        /// <summary>
        /// Gets how many events were offered since the last clear, lost ones included.
        /// </summary>
        public long Offered => _number;

        /// <summary>
        /// Gets or sets the part of the recording filter the bus's own test does not do: the terms that take events
        /// away (<c>-port:60</c>) and keeping terms on fields its own test does not know; null when there is none.
        /// An event it does not show is not stored and takes no number. The bus sets it when its filter is set
        /// (<see cref="BusRecordFilter.TryCompileForRecording"/>); the bus's own test comes before.
        /// </summary>
        public BusRecordFilter? Filter { get; set; }

        /// <summary>
        /// Stores one event.
        /// </summary>
        /// <param name="time">
        /// The time stamp.
        /// </param>
        /// <param name="address">
        /// Where on the bus.
        /// </param>
        /// <param name="value">
        /// The value carried.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="member">
        /// Which device did it.
        /// </param>
        /// <param name="chip">
        /// On a memory bus the number of the chip that made the access by itself, 0 for the processor.
        /// </param>
        public void Add(ulong time, uint address, uint value, BusActivityKind kind, int member, int chip = 0)
        {
            BusRecordFilter? filter = Filter;
            if (filter != null && !filter.Shows(new BusTraceRecord(0, time, address, value, kind, member, chip)))
            {
                return;
            }
            _number++;
            BusTraceOrder? order = Order;
            Store(order != null ? order.Next() : _number, time, address, value, kind, member, chip);
        }

        /// <summary>
        /// Stores a marker the user put in, with an order number the caller took, so one marker on
        /// several buses carries one number and a merged dump shows it once.
        /// </summary>
        /// <param name="number">
        /// The marker's order number, normally <see cref="BusTraceOrder.Next"/> of the machine.
        /// </param>
        /// <param name="time">
        /// The time stamp.
        /// </param>
        /// <param name="text">
        /// What the marker says.
        /// </param>
        public void AddMarker(long number, ulong time, string text)
        {
            _number++;
            int index = _markerTexts.Count;
            _markerTexts.Add(text ?? string.Empty);
            _marks.Add(new BusTraceMark(number, time, text ?? string.Empty));
            Store(number, time, 0, (uint)index, BusActivityKind.None, -1);
        }

        /// <summary>
        /// Gets the markers the user put in since the last clear, oldest first. They are here also when the
        /// record of one was dropped to make room.
        /// </summary>
        public IReadOnlyList<BusTraceMark> Marks => _marks;

        /// <summary>
        /// Gets the text of a marker record.
        /// </summary>
        /// <param name="record">
        /// A record of this recorder for which <see cref="BusTraceRecord.IsMarker"/> is true.
        /// </param>
        /// <returns>
        /// The marker's text; empty when the record is not a marker of this recorder.
        /// </returns>
        public string MarkerText(in BusTraceRecord record)
        {
            if (!record.IsMarker || record.Value >= (uint)_markerTexts.Count)
            {
                return string.Empty;
            }
            return _markerTexts[(int)record.Value];
        }

        /// <summary>
        /// Forgets every record, every marker and both counters. The machine's order counter goes
        /// on counting.
        /// </summary>
        public void Clear()
        {
            ClearCount++;
            _written = 0;
            _number = 0;
            _lost = 0;
            _markerTexts.Clear();
            _marks.Clear();
        }

        /// <summary>
        /// Changes the size of the store. The records kept so far are forgotten.
        /// </summary>
        /// <param name="capacity">
        /// How many records it holds, 1 to <see cref="MaxCapacity"/>.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the capacity is out of range.
        /// </exception>
        public void Resize(int capacity)
        {
            CheckCapacity(capacity);
            if (capacity != _capacity)
            {
                _capacity = capacity;
                _records = null;
            }
            Clear();
        }

        /// <summary>
        /// Gets one kept record, oldest first.
        /// </summary>
        /// <param name="index">
        /// 0 for the oldest kept record, up to <see cref="Count"/> minus 1.
        /// </param>
        /// <returns>
        /// The record.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when no record is kept at that index.
        /// </exception>
        public BusTraceRecord Get(int index)
        {
            int count = Count;
            if (index < 0 || index >= count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "The store keeps " + count + " records.");
            }
            long oldest = _written - count;
            return _records![(int)((oldest + index) % _capacity)];
        }

        /// <summary>
        /// Finds where a record number is, or would be, among the kept records. By number and not by
        /// time: the clock starts again at 0 when the machine is reset, the numbers never do.
        /// </summary>
        /// <param name="number">The record number.</param>
        /// <returns>The index of the first kept record with this number or a higher one; <see cref="Count"/> when there is none.</returns>
        public int FirstAtOrAfter(long number)
        {
            int low = 0;
            int high = Count;
            while (low < high)
            {
                int middle = low + ((high - low) / 2);
                if (Get(middle).Number < number)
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

        // Keeps one numbered record, or counts what is lost when the store is full, and tells whoever
        // waits for records.
        private void Store(long number, ulong time, uint address, uint value, BusActivityKind kind, int member, int chip = 0)
        {
            BusTraceRecord record = new BusTraceRecord(number, time, address, value, kind, member, chip);
            int capacity = _capacity;
            bool full = _written >= capacity;
            if (full)
            {
                _lost++;
            }
            if (!full || Mode == BusTraceFullMode.KeepNewest)
            {
                BusTraceRecord[] records = _records ??= new BusTraceRecord[capacity];
                records[(int)(_written % capacity)] = record;
                _written++;
            }
            Recorded?.Invoke(in record);
        }

        // The size must fit an array and stay within reason.
        private static void CheckCapacity(int capacity)
        {
            if (capacity < 1 || capacity > MaxCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "A bus trace holds 1 to " + MaxCapacity + " records.");
            }
        }
    }
}
