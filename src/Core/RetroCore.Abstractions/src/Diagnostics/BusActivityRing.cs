//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>One bus event on its way from the emulation thread to the viewer.</summary>
    public readonly struct BusActivitySample
    {
        /// <summary>Build a sample.</summary>
        /// <param name="position">Where on the bus.</param>
        /// <param name="kind">What happened.</param>
        /// <param name="value">A value carried with the event (a byte, a word, a frame length), for the recent-events list.</param>
        public BusActivitySample(ulong position, BusActivityKind kind, uint value)
            : this(position, kind, value, MemoryAccessEvent.NoSpace)
        {
        }

        /// <summary>
        /// Build a sample of an access to one memory space.
        /// </summary>
        /// <param name="position">
        /// Where on the bus: the address within <paramref name="space"/>.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="value">
        /// The value read or written.
        /// </param>
        /// <param name="space">
        /// The memory bus's space number, or <see cref="MemoryAccessEvent.NoSpace"/>.
        /// </param>
        public BusActivitySample(ulong position, BusActivityKind kind, uint value, int space)
            : this(position, kind, value, space, 0)
        {
        }

        /// <summary>
        /// Build a sample of an access to memory that a chip made by itself.
        /// </summary>
        /// <param name="position">
        /// The address.
        /// </param>
        /// <param name="kind">
        /// What happened.
        /// </param>
        /// <param name="value">
        /// The value read or written.
        /// </param>
        /// <param name="space">
        /// The memory bus's space number, or <see cref="MemoryAccessEvent.NoSpace"/>.
        /// </param>
        /// <param name="chip">
        /// The number of the chip, 0 for the processor.
        /// </param>
        public BusActivitySample(ulong position, BusActivityKind kind, uint value, int space, int chip)
        {
            Chip = chip;
            Position = position;
            Kind = kind;
            Value = value;
            Space = space;
        }

        /// <summary>Where on the bus.</summary>
        public ulong Position { get; }

        /// <summary>What happened.</summary>
        public BusActivityKind Kind { get; }

        /// <summary>A value carried with the event.</summary>
        public uint Value { get; }

        /// <summary>
        /// The memory space the access went to, on a memory bus that has spaces; otherwise
        /// <see cref="MemoryAccessEvent.NoSpace"/>. Every bus other than the memory bus leaves it there.
        /// </summary>
        public int Space { get; }

        /// <summary>
        /// The number of the chip that made the access on a memory bus; 0 for the processor and on every other bus.
        /// </summary>
        public int Chip { get; }
    }

    /// <summary>
    /// A lock-free single-producer, single-consumer ring of <see cref="BusActivitySample"/>.
    /// The bus pushes from the emulation thread; the viewer drains from its own thread. When the
    /// viewer falls behind the oldest samples are overwritten and counted as dropped; a heat map
    /// does not need every event, it needs the recent ones.
    /// </summary>
    public sealed class BusActivityRing
    {
        private readonly BusActivitySample[] _ring;
        private readonly int _mask;
        private int _write;     // total pushed, wraps through int
        private int _read;      // total drained
        private long _dropped;

        /// <summary>Build a ring with a power-of-two capacity.</summary>
        /// <param name="capacity">Slots; rounded up to a power of two, at least 16.</param>
        public BusActivityRing(int capacity = 4096)
        {
            int size = 16;
            while (size < capacity) size <<= 1;
            _ring = new BusActivitySample[size];
            _mask = size - 1;
        }

        /// <summary>Slots in the ring.</summary>
        public int Capacity
        {
            get { return _ring.Length; }
        }

        /// <summary>Samples overwritten before the viewer read them.</summary>
        public long Dropped
        {
            get { return Volatile.Read(ref _dropped); }
        }

        /// <summary>Samples waiting to be drained.</summary>
        public int Available
        {
            get
            {
                int available = (Volatile.Read(ref _write) - Volatile.Read(ref _read)) & int.MaxValue;
                return available > _ring.Length ? _ring.Length : available;
            }
        }

        /// <summary>Push one sample. Producer thread only. Never blocks, never allocates.</summary>
        /// <param name="position">Where on the bus.</param>
        /// <param name="kind">What happened.</param>
        /// <param name="value">A value carried with the event.</param>
        public void Push(ulong position, BusActivityKind kind, uint value)
        {
            int w = _write;
            _ring[w & _mask] = new BusActivitySample(position, kind, value);
            Volatile.Write(ref _write, w + 1);

            if (((w + 1 - Volatile.Read(ref _read)) & int.MaxValue) > _ring.Length)
            {
                Interlocked.Increment(ref _dropped);
            }
        }

        /// <summary>
        /// Drain every waiting sample into a map, and optionally hand each one to a recent-events
        /// sink. Consumer thread only.
        /// </summary>
        /// <param name="map">Where to record.</param>
        /// <param name="recent">Optional sink for the drained samples, newest last; may be null.</param>
        /// <returns>How many samples were drained.</returns>
        public int Drain(BusActivityMap map, IBusActivityRecentSink? recent)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));

            int w = Volatile.Read(ref _write);
            int r = _read;
            int available = (w - r) & int.MaxValue;
            if (available == 0) return 0;

            // Fell behind by more than a ring: skip the overwritten tail and read the newest ring-full.
            if (available > _ring.Length)
            {
                r = w - _ring.Length;
                available = _ring.Length;
            }

            for (int i = 0; i < available; i++)
            {
                BusActivitySample sample = _ring[(r + i) & _mask];
                map.Record(sample.Position, sample.Kind);
                recent?.Add(sample);
            }

            Volatile.Write(ref _read, r + available);
            return available;
        }

        /// <summary>Forget everything waiting.</summary>
        public void Clear()
        {
            Volatile.Write(ref _read, Volatile.Read(ref _write));
        }
    }

    /// <summary>Receives drained samples one at a time, for a "recent events" list.</summary>
    public interface IBusActivityRecentSink
    {
        /// <summary>One more sample, newer than the previous.</summary>
        /// <param name="sample">The sample.</param>
        void Add(BusActivitySample sample);
    }
}
