//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.Debugger.Symbols.Internal
{
    /// <summary>
    /// Address-keyed lookup over a frozen <see cref="RetroCore.Debugger.Abstractions.Symbols.SymbolEntry"/> array.
    /// Two parallel sorted arrays — <see cref="Addresses"/> and the
    /// corresponding entry index — give O(log N) binary search with one
    /// cache-line per probe and zero allocation on read.
    /// </summary>
    /// <remarks>
    /// <para>The index is built once by <see cref="SymbolTableBuilder"/>
    /// and never mutated after publication. All lookups are pure reads,
    /// thread-safe by construction.</para>
    /// <para>Two lookup modes: <see cref="TryFindExact"/> for operand
    /// decoration (no <c>+offset</c> tolerance) and <see cref="FindNearest"/>
    /// for PC → containing-function resolution (DAP <c>stackTrace</c>,
    /// tracer, disassembler branch-target labels).</para>
    /// </remarks>
    public sealed class AddressIndex
    {
        private readonly uint[] _addresses;
        private readonly int[] _entryIndex;

        /// <summary>Construct from sorted parallel arrays. <paramref name="addresses"/> MUST be sorted ascending; pairs are assumed validated by the builder.</summary>
        public AddressIndex(uint[] addresses, int[] entryIndex)
        {
            if (addresses == null) throw new ArgumentNullException(nameof(addresses));
            if (entryIndex == null) throw new ArgumentNullException(nameof(entryIndex));
            if (addresses.Length != entryIndex.Length)
                throw new ArgumentException("Parallel arrays must have equal length.");
            _addresses = addresses;
            _entryIndex = entryIndex;
        }

        /// <summary>The address-sorted column. Exposed for diagnostics and BenchmarkDotNet runs.</summary>
        public ReadOnlySpan<uint> Addresses => _addresses;

        /// <summary>Number of addresses in the index.</summary>
        public int Count => _addresses.Length;

        /// <summary>Empty index — useful for providers without symbols.</summary>
        public static readonly AddressIndex Empty = new AddressIndex(Array.Empty<uint>(), Array.Empty<int>());

        /// <summary>
        /// Find the entry whose address exactly equals <paramref name="address"/>.
        /// Returns <c>false</c> on miss. O(log N).
        /// </summary>
        /// <param name="address">Address to look up.</param>
        /// <param name="entryIndex">Index into the FrozenSymbolTable's entry array when this returns <c>true</c>.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryFindExact(uint address, out int entryIndex)
        {
            int idx = Array.BinarySearch(_addresses, address);
            if (idx < 0)
            {
                entryIndex = -1;
                return false;
            }
            entryIndex = _entryIndex[idx];
            return true;
        }

        /// <summary>
        /// Find the entry with the largest address ≤ <paramref name="address"/>.
        /// Returns <c>-1</c> when nothing precedes (i.e., <paramref name="address"/>
        /// is below the first symbol). O(log N).
        /// </summary>
        /// <remarks>
        /// This is the "containing function" lookup used everywhere a PC
        /// needs to be labelled with the function it's executing inside
        /// (DAP <c>stackTrace</c>, tracer annotation, halt-log
        /// formatting, listing generator).
        /// </remarks>
        /// <param name="address">PC to resolve.</param>
        /// <returns>Entry index, or <c>-1</c> when no symbol precedes.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int FindNearest(uint address)
        {
            int slot = FindNearestSlot(address);
            return slot < 0 ? -1 : _entryIndex[slot];
        }

        /// <summary>
        /// Find the place in <see cref="Addresses"/> of the largest address not above <paramref name="address"/>.
        /// </summary>
        /// <param name="address">Address to look up.</param>
        /// <returns>The place, or <c>-1</c> when every address is higher. The places below it hold the lower addresses.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int FindNearestSlot(uint address)
        {
            uint[] arr = _addresses;
            int len = arr.Length;
            if (len == 0) return -1;

            // Classic lower-bound binary search — find the largest index
            // whose value is ≤ address. Open-coded rather than using
            // Array.BinarySearch + post-adjust so the hot path is one
            // method call with no intermediate exceptions / boxing.
            int lo = 0;
            int hi = len - 1;
            int best = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                uint v = arr[mid];
                if (v <= address)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return best;
        }

        /// <summary>The entry index of a place in <see cref="Addresses"/>.</summary>
        /// <param name="slot">The place.</param>
        /// <returns>Index into the FrozenSymbolTable's entry array.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int EntryAt(int slot) => _entryIndex[slot];
    }
}
