//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// What a page of the Bus Activity window read from one bus: its transfers, what is on it, its lines, and
    /// the newest bytes. Read under the lock of the machine, and drawn without it.
    /// </summary>
    public sealed class BusReading
    {
        private readonly List<BusTransferRow> _rows = new List<BusTransferRow>();
        private readonly List<BusTraceMark> _marks = new List<BusTraceMark>();
        private readonly List<BusMemberCard> _cards = new List<BusMemberCard>();
        private readonly List<BusLineState> _lines = new List<BusLineState>();
        private readonly byte[] _bytes = new byte[BusDrawing.MostBytes];
        private int _byteCount;

        /// <summary>Makes a reading of a bus.</summary>
        /// <param name="entry">The bus.</param>
        public BusReading(DebugBusEntry entry) => Entry = entry;

        /// <summary>Gets the bus.</summary>
        public DebugBusEntry Entry { get; private set; }

        /// <summary>Gets its recorder; null when it has none.</summary>
        public IBusTraceSource? Trace => Entry.Trace;

        /// <summary>Gets its transfers; null when they are not told for this bus.</summary>
        public IBusTransferSource? Source => Entry.Trace as IBusTransferSource;

        /// <summary>Gets the colours of its devices.</summary>
        public BusMemberColours Colours { get; } = new BusMemberColours();

        /// <summary>Gets the transfers, oldest first.</summary>
        public IReadOnlyList<BusTransferRow> Rows => _rows;

        /// <summary>Gets the marks, oldest first.</summary>
        public IReadOnlyList<BusTraceMark> Marks => _marks;

        /// <summary>Gets what is on the bus, the computer first.</summary>
        public IReadOnlyList<BusMemberCard> Cards => _cards;

        /// <summary>Gets the lines as they stand, for a bus whose lines have names.</summary>
        public IReadOnlyList<BusLineState> Lines => _lines;

        /// <summary>Gets the newest bytes of the newest transfer, oldest first.</summary>
        public ReadOnlySpan<byte> NewestBytes => new ReadOnlySpan<byte>(_bytes, 0, _byteCount);

        /// <summary>Gets whether the computer sent those bytes.</summary>
        public bool BytesGoToDevice { get; private set; }

        /// <summary>Gets whether it records.</summary>
        public bool IsTracing { get; private set; }

        /// <summary>Gets how many records are kept.</summary>
        public int Kept { get; private set; }

        /// <summary>Gets how many were not kept because the store was full.</summary>
        public long Lost { get; private set; }

        /// <summary>Gets how many were not kept and which, e.g. ", 120 older dropped"; empty when all were kept.</summary>
        public string LostText => LostWords(Trace, Lost);

        /// <summary>Says how many records were not kept, and which: a full store drops the oldest, or takes no newer ones.</summary>
        /// <param name="trace">The bus.</param>
        /// <param name="lost">How many.</param>
        /// <returns>The words, with a comma in front; empty for none.</returns>
        public static string LostWords(IBusTraceSource? trace, long lost)
        {
            if (trace == null || lost == 0) return string.Empty;
            return ", " + lost.ToString("N0", CultureInfo.InvariantCulture)
                + (trace.Recorder.Mode == BusTraceFullMode.KeepNewest ? " older dropped" : " newer not kept, the store is full");
        }

        /// <summary>Gets the moment it was read.</summary>
        public ulong Now { get; private set; }

        /// <summary>Gets the clock of the times.</summary>
        public double ClockHz { get; private set; }

        /// <summary>Gets how many transfers went wrong.</summary>
        public int Problems { get; private set; }

        /// <summary>Reads only whether it records and how much it holds.</summary>
        /// <param name="entry">The bus, as it is registered now.</param>
        public void ReadCounts(DebugBusEntry entry)
        {
            Entry = entry;
            IBusTraceSource? trace = entry.Trace;
            IsTracing = trace != null && trace.IsTracing;
            Kept = trace == null ? 0 : trace.Recorder.Count + (trace.LineRecorder?.Count ?? 0);
            Lost = trace == null ? 0 : trace.Recorder.Lost + (trace.LineRecorder?.Lost ?? 0);
        }

        /// <summary>Reads everything.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="entry">The bus, as it is registered now.</param>
        public void Read(MachineBase machine, DebugBusEntry entry)
        {
            ReadCounts(entry);
            BusTraceClock? clock = machine.DebugBuses.Clock;
            Now = clock != null ? clock() : 0;
            ClockHz = machine.CpuClockHz;
            _cards.Clear();
            BusMemberCard.Read(machine, in entry, _cards);
            // The colours go by who comes first, so they are dealt out here, in the order of the cards.
            for (int i = 0; i < _cards.Count; i++) Colours.KeyOf(_cards[i].Number);
            _lines.Clear();
            (entry.Trace as IBusLineSource)?.ReadLines(_lines);
            _marks.Clear();
            if (entry.Trace != null) _marks.AddRange(entry.Trace.Recorder.Marks);
            _byteCount = 0;
            IBusTransferSource? source = Source;
            if (source == null)
            {
                _rows.Clear();
                Problems = 0;
                return;
            }
            BusTransferRow.Update(source, ClockHz, _rows);
            Problems = 0;
            for (int i = 0; i < _rows.Count; i++) Problems += _rows[i].IsFailed ? 1 : 0;
            ReadNewestBytes(source);
        }

        // The end of the data of the newest transfer. One that has none, e.g. a question whether the drive is
        // ready, shows none.
        private void ReadNewestBytes(IBusTransferSource source)
        {
            IReadOnlyList<BusTransfer> all = source.Transfers;
            if (all.Count == 0) return;
            BusTransfer transfer = all[all.Count - 1];
            List<byte>? data = transfer.BytesFromDevice > 0 ? transfer.DataFromDevice : transfer.BytesToDevice > 0 ? transfer.DataToDevice : null;
            BytesGoToDevice = transfer.BytesFromDevice == 0;
            if (data == null) return;
            _byteCount = Math.Min(data.Count, _bytes.Length);
            for (int i = 0; i < _byteCount; i++) _bytes[i] = data[data.Count - _byteCount + i];
        }
    }
}
