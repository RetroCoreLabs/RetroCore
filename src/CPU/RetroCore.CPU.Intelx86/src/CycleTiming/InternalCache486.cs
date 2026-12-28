//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// Which lines the 486's on-chip cache holds: 8 KB in 128 sets of 4 lines of 16 bytes, for code and data.
    /// </summary>
    /// <remarks>
    /// <para>Only the line addresses are kept, no data. The cache is write-through, so memory always holds
    /// the same bytes, and the core reads them from there; the cache decides how long that takes.</para>
    /// <para>Source of the replacement rules: Embedded Intel486 Processor Family Developer's Manual
    /// (273021-001, 1997), section 7.5, pages 7-8 and 7-9.</para>
    /// </remarks>
    internal sealed class InternalCache486
    {
        private const int Sets = 128;
        private const int Ways = 4;

        // A line address is 28 bits, so this bit is free to tell a valid entry from an empty one (0).
        private const uint Valid = 0x80000000u;

        // The bits B0, B1 and B2 of a set, as the manual names them.
        private const int LowPairUsedLast = 1;
        private const int Way0UsedLast = 2;
        private const int Way2UsedLast = 4;

        // What using a way does to the three bits, four bits for each way with way 0 lowest: the bit of the
        // other pair is kept, and the bits on the way to this one are set or cleared.
        private const int KeptBits = (Way2UsedLast << 0) | (Way2UsedLast << 4) | (Way0UsedLast << 8) | (Way0UsedLast << 12);
        private const int SetBits = ((LowPairUsedLast | Way0UsedLast) << 0) | (LowPairUsedLast << 4) | (Way2UsedLast << 8);

        private readonly uint[] _lines = new uint[Sets * Ways];
        private readonly byte[] _lastUsed = new byte[Sets];

        /// <summary>
        /// Looks a line up and, when it is there, marks it as the last used of its set.
        /// </summary>
        /// <param name="line">Physical address divided by 16.</param>
        /// <returns>True when the cache holds the line.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Contains(uint line)
        {
            int set = (int)(line & (Sets - 1));
            int way = FindWay(set, line | Valid);
            if (way < 0) return false;
            MarkUsed(set, way);
            return true;
        }

        /// <summary>
        /// Puts a line in: over an empty entry of its set if there is one, else over the least recently used.
        /// </summary>
        /// <param name="line">Physical address divided by 16, of a line the cache does not hold.</param>
        internal void Allocate(uint line)
        {
            int set = (int)(line & (Sets - 1));
            int way = FindWay(set, 0u);
            if (way < 0)
            {
                int used = _lastUsed[set];
                way = (used & LowPairUsedLast) == 0
                    ? ((used & Way0UsedLast) == 0 ? 0 : 1)
                    : ((used & Way2UsedLast) == 0 ? 2 : 3);
            }
            _lines[set * Ways + way] = line | Valid;
            MarkUsed(set, way);
        }

        /// <summary>
        /// Drops a line, as another bus master's write to it does.
        /// </summary>
        /// <param name="line">Physical address divided by 16.</param>
        internal void Invalidate(uint line)
        {
            int set = (int)(line & (Sets - 1));
            int way = FindWay(set, line | Valid);
            if (way >= 0) _lines[set * Ways + way] = 0u;
        }

        /// <summary>
        /// Empties the cache.
        /// </summary>
        internal void Flush()
        {
            Array.Clear(_lines);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FindWay(int set, uint entry)
        {
            // All four at once: every memory access and every code block looks here. A set number is below
            // Sets, so the four entries are inside the array.
            Vector128<uint> ways = Vector128.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(_lines), (nuint)(set * Ways));
            uint found = Vector128.Equals(ways, Vector128.Create(entry)).ExtractMostSignificantBits();
            if (found != 0) return BitOperations.TrailingZeroCount(found);
            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void MarkUsed(int set, int way)
        {
            int shift = way * 4;
            int used = _lastUsed[set] & (KeptBits >> shift);
            used |= (SetBits >> shift) & 0xF;
            _lastUsed[set] = (byte)used;
        }
    }
}
