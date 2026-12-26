//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// The model behind a bus activity heat map: a bus's positions (addresses, ports, registers,
    /// lines, stations) folded into a fixed number of cells, with per-kind hit counts, a fading heat
    /// value per cell, and running totals. Bus-neutral: an <see cref="IBusActivitySource"/> turns
    /// one bus's events into <see cref="Record"/> calls, and a viewer paints the cells.
    /// </summary>
    /// <remarks>
    /// <para><b>Single-threaded by design.</b> Nothing here takes a lock. Sources collect events on
    /// the emulation thread into a lock-free ring and drain them into the map on the viewer's thread
    /// (<see cref="IBusActivitySource.Pump"/>), so the map is only ever touched from one thread and
    /// the hot path never pays for the viewer.</para>
    /// <para>Positions are folded with a shift: <c>cell = position &gt;&gt; Shift</c>, where the
    /// shift is the smallest that fits <see cref="Extent"/> positions into at most
    /// <see cref="CellCount"/> cells. A 64 KB space in 65 536 cells is one byte per cell; a 16 MB
    /// space in 65 536 cells is 256 bytes per cell.</para>
    /// </remarks>
    public sealed class BusActivityMap
    {
        /// <summary>Default cell budget: a 256 × 256 picture.</summary>
        public const int DefaultCellCount = 65536;

        /// <summary>Full heat, set on every record and faded by <see cref="Decay"/>.</summary>
        public const byte FullHeat = 255;

        private readonly uint[] _hits;        // CellCount * BusActivityKinds.Count
        private readonly byte[] _heat;        // CellCount
        private readonly byte[] _lastKind;    // CellCount, dense kind index + 1 (0 = never touched)
        private readonly long[] _totals;      // BusActivityKinds.Count

        /// <summary>
        /// Build a map over a bus with <paramref name="extent"/> positions.
        /// </summary>
        /// <param name="extent">How many positions the bus has (addresses, lines, stations). At least 1.</param>
        /// <param name="maxCells">Cell budget; the real cell count is the extent folded by a power of two to fit.</param>
        public BusActivityMap(ulong extent, int maxCells = DefaultCellCount)
        {
            if (extent == 0) extent = 1;
            if (maxCells < 1) maxCells = 1;
            Extent = extent;

            int shift = 0;
            while (((extent - 1) >> shift) + 1 > (ulong)maxCells) shift++;
            Shift = shift;
            CellCount = (int)(((extent - 1) >> shift) + 1);

            _hits = new uint[CellCount * BusActivityKinds.Count];
            _heat = new byte[CellCount];
            _lastKind = new byte[CellCount];
            _totals = new long[BusActivityKinds.Count];
        }

        /// <summary>Number of positions on the bus.</summary>
        public ulong Extent { get; }

        /// <summary>How many positions fold into one cell, as a shift count.</summary>
        public int Shift { get; }

        /// <summary>Positions per cell: 1 &lt;&lt; <see cref="Shift"/>.</summary>
        public ulong PositionsPerCell
        {
            get { return 1UL << Shift; }
        }

        /// <summary>Number of cells.</summary>
        public int CellCount { get; }

        /// <summary>Records since the last <see cref="Clear"/>.</summary>
        public long TotalRecords { get; private set; }

        /// <summary>Heat per cell, 0 (cold) to <see cref="FullHeat"/>.</summary>
        public ReadOnlySpan<byte> Heat
        {
            get { return _heat; }
        }

        /// <summary>Record one event at a position.</summary>
        /// <param name="position">Where on the bus; positions past <see cref="Extent"/> fold into the last cell.</param>
        /// <param name="kind">Exactly one kind. A mask with several bits records nothing.</param>
        public void Record(ulong position, BusActivityKind kind)
        {
            int kindIndex = BusActivityKinds.IndexOf(kind);
            if (kindIndex < 0) return;

            int cell = CellOf(position);
            _hits[cell * BusActivityKinds.Count + kindIndex]++;
            _heat[cell] = FullHeat;
            _lastKind[cell] = (byte)(kindIndex + 1);
            _totals[kindIndex]++;
            TotalRecords++;
        }

        /// <summary>Fade every warm cell by <paramref name="amount"/>; call once per repaint.</summary>
        /// <param name="amount">How much to subtract, clamped at zero.</param>
        public void Decay(int amount)
        {
            if (amount <= 0) return;
            for (int i = 0; i < _heat.Length; i++)
            {
                int h = _heat[i];
                if (h == 0) continue;
                h -= amount;
                _heat[i] = h < 0 ? (byte)0 : (byte)h;
            }
        }

        /// <summary>Forget everything.</summary>
        public void Clear()
        {
            Array.Clear(_hits, 0, _hits.Length);
            Array.Clear(_heat, 0, _heat.Length);
            Array.Clear(_lastKind, 0, _lastKind.Length);
            Array.Clear(_totals, 0, _totals.Length);
            TotalRecords = 0;
        }

        /// <summary>The cell a position falls in.</summary>
        /// <param name="position">A bus position.</param>
        /// <returns>Cell index, clamped to the last cell.</returns>
        public int CellOf(ulong position)
        {
            ulong cell = position >> Shift;
            return cell >= (ulong)CellCount ? CellCount - 1 : (int)cell;
        }

        /// <summary>The first position of a cell.</summary>
        /// <param name="cell">Cell index.</param>
        /// <returns>The position.</returns>
        public ulong FirstPositionOf(int cell)
        {
            return (ulong)cell << Shift;
        }

        /// <summary>Hits of one kind in one cell.</summary>
        /// <param name="cell">Cell index.</param>
        /// <param name="kind">One kind.</param>
        /// <returns>The count, 0 for an unknown kind.</returns>
        public uint HitsAt(int cell, BusActivityKind kind)
        {
            int kindIndex = BusActivityKinds.IndexOf(kind);
            if (kindIndex < 0 || cell < 0 || cell >= CellCount) return 0;
            return _hits[cell * BusActivityKinds.Count + kindIndex];
        }

        /// <summary>Hits of every kind under a mask in one cell.</summary>
        /// <param name="cell">Cell index.</param>
        /// <param name="mask">Kinds to count.</param>
        /// <returns>The sum.</returns>
        public ulong HitsAt(int cell, int mask)
        {
            if (cell < 0 || cell >= CellCount) return 0;
            ulong sum = 0;
            int baseIndex = cell * BusActivityKinds.Count;
            for (int k = 0; k < BusActivityKinds.Count; k++)
            {
                if ((mask & (1 << k)) != 0) sum += _hits[baseIndex + k];
            }

            return sum;
        }

        /// <summary>
        /// The kind with the most hits in a cell among those in the mask, or <see cref="BusActivityKind.None"/>
        /// when the cell has none of them. Ties go to the kind recorded last when it is in the mask,
        /// else to the lowest bit.
        /// </summary>
        /// <param name="cell">Cell index.</param>
        /// <param name="mask">Kinds to consider.</param>
        /// <returns>The dominant kind.</returns>
        public BusActivityKind DominantKind(int cell, int mask)
        {
            if (cell < 0 || cell >= CellCount) return BusActivityKind.None;
            int baseIndex = cell * BusActivityKinds.Count;
            int best = -1;
            uint bestHits = 0;
            int last = _lastKind[cell] - 1;
            for (int k = 0; k < BusActivityKinds.Count; k++)
            {
                if ((mask & (1 << k)) == 0) continue;
                uint h = _hits[baseIndex + k];
                if (h == 0) continue;
                if (h > bestHits || (h == bestHits && k == last))
                {
                    best = k;
                    bestHits = h;
                }
            }

            return best < 0 ? BusActivityKind.None : BusActivityKinds.All[best];
        }

        /// <summary>The kind recorded most recently in a cell, or None when never touched.</summary>
        /// <param name="cell">Cell index.</param>
        /// <returns>The kind.</returns>
        public BusActivityKind LastKind(int cell)
        {
            if (cell < 0 || cell >= CellCount) return BusActivityKind.None;
            int k = _lastKind[cell] - 1;
            return k < 0 ? BusActivityKind.None : BusActivityKinds.All[k];
        }

        /// <summary>Total records of one kind since the last <see cref="Clear"/>.</summary>
        /// <param name="kind">One kind.</param>
        /// <returns>The total.</returns>
        public long TotalOf(BusActivityKind kind)
        {
            int kindIndex = BusActivityKinds.IndexOf(kind);
            return kindIndex < 0 ? 0 : _totals[kindIndex];
        }
    }
}
