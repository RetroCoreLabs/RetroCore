//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus
{
    /// <summary>
    /// The memory bus as a <see cref="IBusActivitySource"/>: every CPU read, write, fetch and port
    /// access on an <see cref="ISystemBus"/>, folded by address into a <see cref="BusActivityMap"/>.
    /// </summary>
    /// <remarks>
    /// <para>Uses the bus's <see cref="ISystemBus.MemoryStreamer"/> slot, the one high-rate hook the
    /// bus has (the <c>MemoryAccessed</c> event does not fire on every access). The streamer's own
    /// lock-free ring does the thread hand-off, so this source does not use the base class ring:
    /// <see cref="Pump"/> asks the streamer to process its batch, and the batch handler records
    /// straight into the map on the viewer's thread.</para>
    /// <para>Whatever streamer was in the slot before is put back on <see cref="BusActivitySourceBase.Detach"/>, so a
    /// trace running at the same time is paused by the viewer, not destroyed. The memory bus's own
    /// trace (<see cref="MemoryBusTrace"/>, used by the bus.* commands and the MCP) is not paused:
    /// the window's streamer hands it every access.</para>
    /// <para>Port accesses share the address axis with memory (a port number is recorded at that
    /// position) because the bus reports them through the same hook with <c>IORead</c> /
    /// <c>IOWrite</c>; the kind tells them apart.</para>
    /// <para>On a bus with memory spaces each sample carries the space the access went to, and
    /// <see cref="DescribeSample"/> names it, so on-board I/O address 0 and on-board memory address
    /// 0 read as two different places in the recent-events list. The heat map is still drawn by
    /// address alone, so the same address in two spaces shares one cell.</para>
    /// </remarks>
    public sealed class MemoryBusActivitySource : BusActivitySourceBase
    {
        /// <summary>Ring slots in the streamer. 64 K events is about a frame of a fast CPU.</summary>
        private const int StreamerCapacity = 65536;

        private readonly ISystemBus _bus;
        private MemoryStreamer? _streamer;
        private IMemoryStreamer? _previous;
        private long _droppedBeforeThisStreamer;

        /// <summary>Build the source over a bus.</summary>
        /// <param name="name">Picker name, normally "Memory".</param>
        /// <param name="bus">The bus.</param>
        /// <param name="addressExtent">Number of addresses: the CPU's address mask plus one.</param>
        public MemoryBusActivitySource(string name, ISystemBus bus, ulong addressExtent)
            : base(name, "Address", addressExtent,
                BusActivityKind.Read | BusActivityKind.Write | BusActivityKind.Execute
                | BusActivityKind.IoRead | BusActivityKind.IoWrite | BusActivityKind.Dma)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        }

        /// <inheritdoc/>
        public override long Dropped
        {
            get { return _droppedBeforeThisStreamer + (_streamer?.TotalEventsDropped ?? 0); }
        }

        /// <inheritdoc/>
        public override int Pump(IBusActivityRecentSink? recent)
        {
            MemoryStreamer? streamer = _streamer;
            BusActivityMap? map = Map;
            if (streamer == null || map == null) return 0;

            _pumpMap = map;
            _pumpRecent = recent;
            try
            {
                return streamer.ProcessEvents();
            }
            finally
            {
                _pumpMap = null;
                _pumpRecent = null;
            }
        }

        /// <inheritdoc/>
        public override string DescribePosition(ulong position)
        {
            int digits = Extent > 0x1000000 ? 8 : Extent > 0x10000 ? 6 : 4;
            return "0x" + position.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        public override string DescribeSample(BusActivitySample sample)
        {
            string what = sample.Kind == BusActivityKind.IoRead || sample.Kind == BusActivityKind.IoWrite
                ? "port 0x" + sample.Position.ToString("X", CultureInfo.InvariantCulture)
                : DescribePosition(sample.Position);
            string space = SpaceName(sample.Space);
            if (space.Length > 0)
            {
                what = space + " " + what;
            }
            string who = sample.Chip > 0 ? NameOfChip(_bus, sample.Chip) + " " : string.Empty;
            return who + BusActivityKinds.NameOf(sample.Kind) + " " + what + " = 0x" + sample.Value.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <inheritdoc/>
        protected override void OnAttach()
        {
            _previous = _bus.MemoryStreamer;
            _droppedBeforeThisStreamer = 0;
            _streamer = new MemoryStreamer(StreamerCapacity);
            _streamer.OnEventsBatch = OnBatch;

            // Only a running bus trace is handed every access on: any other streamer that was in
            // the slot is paused while the window watches, as before, and comes back after.
            _streamer.Next = _previous as MemoryBusTrace;
            _bus.MemoryStreamer = _streamer;
        }

        /// <inheritdoc/>
        protected override void OnDetach()
        {
            MemoryStreamer? streamer = _streamer;
            _streamer = null;
            if (ReferenceEquals(_bus.MemoryStreamer, streamer))
            {
                // A bus trace below the window that was switched off meanwhile leaves the chain
                // here, so the CPU gets its direct path to RAM back.
                _bus.MemoryStreamer = _previous is MemoryBusTrace trace ? trace.StreamerToRestore() : _previous;
            }

            _previous = null;
            if (streamer != null)
            {
                _droppedBeforeThisStreamer += streamer.TotalEventsDropped;
                streamer.OnEventsBatch = null;
                streamer.Dispose();
            }
        }

        // Set only for the duration of Pump, which is the only caller of ProcessEvents, so the batch
        // handler always runs on the viewer's thread with these in place.
        private BusActivityMap? _pumpMap;
        private IBusActivityRecentSink? _pumpRecent;

        /// <summary>Record one drained batch into the map. Viewer thread, inside <see cref="Pump"/>.</summary>
        /// <param name="events">The batch.</param>
        private void OnBatch(ReadOnlySpan<MemoryAccessEvent> events)
        {
            BusActivityMap? map = _pumpMap;
            if (map == null) return;
            IBusActivityRecentSink? recent = _pumpRecent;

            for (int i = 0; i < events.Length; i++)
            {
                MemoryAccessEvent e = events[i];
                BusActivityKind kind = KindOf(e.AccessType);
                if (kind == BusActivityKind.None) continue;
                map.Record(e.Address, kind);
                // The picture shows a chip's accesses as DMA; the list names the chip and says what it did.
                if (e.Chip > 0) kind = KindOf(e.AccessType & ~MemoryAccessType.DMA);
                recent?.Add(new BusActivitySample(e.Address, kind, e.Value, e.Space, e.Chip));
            }
        }

        /// <summary>
        /// The name of a chip that uses a bus by itself.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="chip">
        /// Its number, 1 or more.
        /// </param>
        /// <returns>
        /// The name, or "chip N" when the bus has none by that number.
        /// </returns>
        internal static string NameOfChip(ISystemBus bus, int chip)
        {
            System.Collections.Generic.IReadOnlyList<string> names = bus.ChipsOnBus;
            return chip <= names.Count ? names[chip - 1] : "chip " + chip.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The name the machine gave a memory space ("OBIO", "OBMEM"), or "space N" when the bus has
        /// no space with that number; empty for <see cref="MemoryAccessEvent.NoSpace"/>.
        /// </summary>
        /// <param name="space">
        /// The sample's space number.
        /// </param>
        /// <returns>
        /// The name, or empty.
        /// </returns>
        private string SpaceName(int space)
        {
            if (space == MemoryAccessEvent.NoSpace)
            {
                return string.Empty;
            }
            System.Collections.Generic.IReadOnlyList<IMemorySpace>? spaces = _bus.MemorySpaces;
            if (spaces != null && space >= 0 && space < spaces.Count)
            {
                return spaces[space].Name;
            }
            return "space " + space.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Map the bus's access type to one activity kind. Debug reads are not activity.</summary>
        /// <param name="type">The access type flags.</param>
        /// <returns>One kind, or None to skip.</returns>
        private static BusActivityKind KindOf(MemoryAccessType type)
        {
            if ((type & MemoryAccessType.Debug) != 0) return BusActivityKind.None;
            if ((type & MemoryAccessType.Execute) != 0) return BusActivityKind.Execute;
            if ((type & MemoryAccessType.DMA) != 0) return BusActivityKind.Dma;
            if ((type & MemoryAccessType.IOWrite) != 0) return BusActivityKind.IoWrite;
            if ((type & MemoryAccessType.IORead) != 0) return BusActivityKind.IoRead;
            if ((type & MemoryAccessType.Write) != 0) return BusActivityKind.Write;
            if ((type & MemoryAccessType.Read) != 0) return BusActivityKind.Read;
            return BusActivityKind.None;
        }
    }
}
