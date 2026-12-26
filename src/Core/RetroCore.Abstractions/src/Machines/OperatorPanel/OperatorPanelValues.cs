//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// The lamp values of one moment, as the UI draws them: each panel value and, per bit, how
    /// bright its lamp glows.
    /// </summary>
    public sealed class OperatorPanelSnapshot
    {
        /// <summary>Make an empty snapshot for a number of panel values.</summary>
        /// <param name="sources">The number of panel values.</param>
        public OperatorPanelSnapshot(int sources)
        {
            Values = new ulong[sources];
            Brightness = new ushort[sources * 64];
        }

        /// <summary>
        /// Gets each panel value at the moment the snapshot was made.
        /// </summary>
        public ulong[] Values { get; }

        /// <summary>
        /// Gets the brightness of each bit, 0 (dark) to 65535 (fully on): the share of samples
        /// in which the bit was on. Index = value index times 64 plus the bit (0 = lowest).
        /// </summary>
        public ushort[] Brightness { get; }

        /// <summary>
        /// Gets the number of samples the brightness is made from; 0 when the machine did not run
        /// (then every bit is fully on or off as its value says).
        /// </summary>
        public int Samples { get; internal set; }

        /// <summary>
        /// Gets the number of this snapshot, counting from 1; it goes up with each publish.
        /// </summary>
        public long Sequence { get; internal set; }

        /// <summary>Gets the brightness of one bit of one value.</summary>
        /// <param name="source">The value index.</param>
        /// <param name="bit">The bit, 0 = lowest.</param>
        /// <returns>0 (dark) to 65535 (fully on).</returns>
        public ushort BrightnessOf(int source, int bit) => Brightness[(source * 64) + bit];
    }

    /// <summary>
    /// The machine side of a live operator panel: it collects the panel values the machine samples
    /// on its own thread, turns them into a lamp brightness per bit, and hands the result to the UI
    /// without locks.
    /// </summary>
    /// <remarks>
    /// <para><b>Glow.</b> A real lamp whose bit is on only part of the time looks dim. The machine
    /// calls <see cref="Add"/> for each value and then <see cref="EndSample"/> every N
    /// instructions (N is a machine setting); a lamp's brightness is the share of samples with its
    /// bit on (Ronny 2026-12-02). The counts are kept as 16 bit planes per value (a carry ripples
    /// through the planes), so one sample of a 64-bit value costs a few AND and XOR operations
    /// whatever its bits are.</para>
    /// <para><b>Hand-over.</b> The machine calls <see cref="Publish"/> once per run slice (a
    /// display tick); the newest snapshot is swapped into a mailbox with one
    /// <see cref="Interlocked.Exchange(ref int, int)"/>, as <c>FrameBufferExchange</c> does for
    /// frames, and the UI takes it with <see cref="TryTake"/>. Three snapshots are made once;
    /// nothing is allocated after that. One consumer only (the UI); a reader on the machine thread
    /// (the <c>panel.show</c> command) uses <see cref="Capture"/> instead.</para>
    /// <para><b>Watchers.</b> A drawn panel counts itself in (<see cref="AddWatcher"/>) while it is
    /// visible. A machine may skip sampling, and must skip lamps that show its running state only
    /// "while the panel is visibly open", when <see cref="Watched"/> is false.</para>
    /// </remarks>
    public sealed class OperatorPanelValues
    {
        /// <summary>The number of bit planes per value: counts up to 65535 samples.</summary>
        private const int Planes = 16;

        /// <summary>The most samples counted between two publishes.</summary>
        private const int MaxSamples = 65535;

        /// <summary>Snapshot slots in the triple buffer.</summary>
        private const int BufferCount = 3;

        /// <summary>The slot-index bits of the mailbox word.</summary>
        private const int IndexMask = 0x3;

        /// <summary>Set in the mailbox word when it holds a snapshot not yet taken.</summary>
        private const int DirtyBit = 0x4;

        /// <summary>The three snapshots.</summary>
        private readonly OperatorPanelSnapshot[] _buffers = new OperatorPanelSnapshot[BufferCount];

        /// <summary>The bit planes: value s, plane k at s times 16 plus k.</summary>
        private readonly ulong[] _planes;

        /// <summary>The producer's slot.</summary>
        private int _back = 1;

        /// <summary>The consumer's slot.</summary>
        private int _front;

        /// <summary>The mailbox: a slot index, plus <see cref="DirtyBit"/> when fresh.</summary>
        private int _flags = 2;

        /// <summary>Samples counted since the last publish.</summary>
        private int _samples;

        /// <summary>Snapshots published so far.</summary>
        private long _sequence;

        /// <summary>Drawn panels that are visible now.</summary>
        private int _watchers;

        /// <summary>Make the store for a number of panel values.</summary>
        /// <param name="sources">The number of panel values, 1 or more.</param>
        /// <exception cref="ArgumentOutOfRangeException">When <paramref name="sources"/> is less than 1.</exception>
        public OperatorPanelValues(int sources)
        {
            if (sources < 1) throw new ArgumentOutOfRangeException(nameof(sources), "A panel has one or more values.");
            Sources = sources;
            _planes = new ulong[sources * Planes];
            for (int i = 0; i < BufferCount; i++) _buffers[i] = new OperatorPanelSnapshot(sources);
        }

        /// <summary>
        /// Gets the number of panel values.
        /// </summary>
        public int Sources { get; }

        /// <summary>
        /// Gets the number of samples counted since the last publish.
        /// </summary>
        public int PendingSamples => _samples;

        /// <summary>
        /// Gets a value indicating whether a drawn panel is visible now.
        /// </summary>
        public bool Watched => Volatile.Read(ref _watchers) > 0;

        /// <summary>A drawn panel became visible. Any thread.</summary>
        public void AddWatcher() => Interlocked.Increment(ref _watchers);

        /// <summary>A drawn panel was hidden or closed. Any thread.</summary>
        public void RemoveWatcher()
        {
            if (Interlocked.Decrement(ref _watchers) < 0) Interlocked.Exchange(ref _watchers, 0);
        }

        /// <summary>
        /// Count one value into the current sample. Machine thread only; call
        /// <see cref="EndSample"/> after the last value of the sample.
        /// </summary>
        /// <param name="source">The value index.</param>
        /// <param name="value">The value now.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(int source, ulong value)
        {
            if (_samples >= MaxSamples) return;

            // Bit-sliced counter: add 1 to the count of every bit set in value. The carry ripples
            // up the planes and stops as soon as no bit carries, usually after one or two planes.
            int b = source * Planes;
            ulong carry = value;
            for (int k = 0; k < Planes && carry != 0; k++)
            {
                ulong plane = _planes[b + k];
                _planes[b + k] = plane ^ carry;
                carry &= plane;
            }
        }

        /// <summary>
        /// End the current sample. Machine thread only.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void EndSample()
        {
            if (_samples < MaxSamples) _samples++;
        }

        /// <summary>
        /// Publish a snapshot of the current values and the brightness counted since the last
        /// publish, then start counting again. Machine thread only, once per run slice.
        /// </summary>
        /// <param name="current">The values now (one per source); bits with no samples counted show as these.</param>
        public void Publish(ReadOnlySpan<ulong> current)
        {
            OperatorPanelSnapshot target = _buffers[_back];
            Fill(target, current);
            target.Sequence = ++_sequence;
            Array.Clear(_planes);
            _samples = 0;

            // Swap our back slot into the mailbox; whatever was there becomes our back slot. The
            // exchange is a full barrier, so the values written above are visible to the consumer.
            int previous = Interlocked.Exchange(ref _flags, DirtyBit | _back);
            _back = previous & IndexMask;
        }

        /// <summary>
        /// Fill a snapshot from the current values and the counts so far, without publishing or
        /// resetting. Machine thread only (for commands that read the panel there).
        /// </summary>
        /// <param name="target">The snapshot to fill; made for the same number of values.</param>
        /// <param name="current">The values now.</param>
        public void Capture(OperatorPanelSnapshot target, ReadOnlySpan<ulong> current)
        {
            ArgumentNullException.ThrowIfNull(target);
            Fill(target, current);
            target.Sequence = _sequence;
        }

        /// <summary>
        /// Take the newest published snapshot. The UI thread only (one consumer).
        /// </summary>
        /// <param name="snapshot">The snapshot; stays valid until the next call.</param>
        /// <returns>True when a snapshot newer than the last one taken was there.</returns>
        public bool TryTake(out OperatorPanelSnapshot snapshot)
        {
            if ((Volatile.Read(ref _flags) & DirtyBit) == 0)
            {
                snapshot = _buffers[_front];
                return false;
            }

            int previous = Interlocked.Exchange(ref _flags, _front);
            _front = previous & IndexMask;
            snapshot = _buffers[_front];
            return true;
        }

        /// <summary>Write values and brightness into a snapshot.</summary>
        /// <param name="target">The snapshot.</param>
        /// <param name="current">The values now.</param>
        private void Fill(OperatorPanelSnapshot target, ReadOnlySpan<ulong> current)
        {
            int n = Sources;
            if (current.Length < n) throw new ArgumentException("One value per panel source is needed.", nameof(current));
            if (target.Values.Length != n) throw new ArgumentException("The snapshot is for another panel.", nameof(target));
            int samples = _samples;
            ushort[] bright = target.Brightness;
            for (int s = 0; s < n; s++)
            {
                ulong v = current[s];
                target.Values[s] = v;
                int o = s * 64;
                if (samples == 0)
                {
                    for (int bit = 0; bit < 64; bit++) bright[o + bit] = ((v >> bit) & 1) != 0 ? (ushort)65535 : (ushort)0;
                    continue;
                }

                int b = s * Planes;
                for (int bit = 0; bit < 64; bit++)
                {
                    int count = 0;
                    for (int k = 0; k < Planes; k++) count |= (int)((_planes[b + k] >> bit) & 1) << k;
                    bright[o + bit] = (ushort)((count * 65535L) / samples);
                }
            }

            target.Samples = samples;
        }
    }
}
