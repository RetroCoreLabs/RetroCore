//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Abstractions.Cpu
{
    /// <summary>
    /// The lines of a data cache that a CPU may load from and store to without asking its memory path
    /// again: those its last loads and stores hit, as long as the same access again gives the same
    /// line and changes nothing but the data.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The counterpart of <see cref="InstructionWindow"/> for data. It holds one 32-byte block for each
    /// place of a 4 KB page, by virtual address. The arrays belong to the cache, which keeps them right:
    /// it takes the key of a block away when the tags of its set or the translation of its page change.
    /// </para>
    /// <para>
    /// The memory path opens the window, one side for loads and one for stores, after an access for which
    /// all keys of that side are right. Whoever changes the translations as a whole closes it, which costs
    /// less than taking every key away.
    /// </para>
    /// </remarks>
    public sealed class DataWindow
    {
        private const int BlockShift = 5;                     // 32 bytes
        private const uint InBlockMask = (1u << BlockShift) - 1;
        private const int PlaceMask = 127;                    // the blocks of 4 KB
        private const int WordsPerBlock = 8;

        private readonly uint[] _loadKeys;
        private readonly int[] _loadLines;
        private readonly uint[] _storeKeys;
        private readonly int[] _storeLines;
        private readonly uint[] _words;

        /// <summary>
        /// True while loads may use the window.
        /// </summary>
        public bool LoadsOpen;

        /// <summary>
        /// True while stores may use the window.
        /// </summary>
        public bool StoresOpen;

        /// <summary>
        /// The loads answered so far.
        /// </summary>
        public long Loads;

        /// <summary>
        /// The stores done so far.
        /// </summary>
        public long Stores;

        /// <summary>
        /// Creates a closed window on the arrays of a cache.
        /// </summary>
        /// <param name="loadKeys">
        /// For each of the 128 blocks of a page, the virtual address of the block with the address
        /// space (ASI) in its low 5 bits, or a value no access gives.
        /// </param>
        /// <param name="loadLines">
        /// The line of the cache each of them is in.
        /// </param>
        /// <param name="storeKeys">
        /// As <paramref name="loadKeys"/>, for stores.
        /// </param>
        /// <param name="storeLines">
        /// As <paramref name="loadLines"/>, for stores.
        /// </param>
        /// <param name="words">
        /// The data of the cache, eight words for each line.
        /// </param>
        /// <param name="pinned">
        /// <c>true</c> when all five arrays are pinned (they never move in memory), so that generated
        /// code can use the window by their addresses.
        /// </param>
        public DataWindow(uint[] loadKeys, int[] loadLines, uint[] storeKeys, int[] storeLines, uint[] words, bool pinned = false)
        {
            IsPinned = pinned;
            _loadKeys = loadKeys;
            _loadLines = loadLines;
            _storeKeys = storeKeys;
            _storeLines = storeLines;
            _words = words;
        }

        /// <summary>
        /// True when the arrays never move in memory.
        /// </summary>
        public bool IsPinned { get; }

        /// <summary>
        /// For each place, address bits 11:5, the block loads may use it for: its virtual address with
        /// the ASI in the low 5 bits.
        /// </summary>
        public uint[] LoadKeys => _loadKeys;

        /// <summary>
        /// The cache line of each block of <see cref="LoadKeys"/>.
        /// </summary>
        public int[] LoadLines => _loadLines;

        /// <summary>
        /// As <see cref="LoadKeys"/>, for stores.
        /// </summary>
        public uint[] StoreKeys => _storeKeys;

        /// <summary>
        /// The cache line of each block of <see cref="StoreKeys"/>.
        /// </summary>
        public int[] StoreLines => _storeLines;

        /// <summary>
        /// The data, eight words for each line; bits 31:24 of a word are its first byte.
        /// </summary>
        public uint[] Words => _words;

        /// <summary>
        /// Closes the window for loads and stores: the memory path answers until it opens it again.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Close()
        {
            LoadsOpen = false;
            StoresOpen = false;
        }

        /// <summary>
        /// Loads a byte, halfword or word.
        /// </summary>
        /// <param name="address">
        /// The virtual address, aligned to <paramref name="sizeBytes"/>.
        /// </param>
        /// <param name="asi">
        /// The address space.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <returns>
        /// <c>false</c> when the window does not hold the address: the memory path answers.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryLoad(uint address, int asi, int sizeBytes, out uint value)
        {
            int place = (int)(address >> BlockShift) & PlaceMask;
            if (!LoadsOpen || _loadKeys[place] != ((address & ~InBlockMask) | (uint)asi))
            {
                value = 0;
                return false;
            }
            Loads++;
            uint word = _words[(_loadLines[place] * WordsPerBlock) + (int)((address & InBlockMask) >> 2)];
            value = sizeBytes == 4 ? word : (word >> Shift(address, sizeBytes)) & Mask(sizeBytes);
            return true;
        }

        /// <summary>
        /// Stores a byte, halfword or word.
        /// </summary>
        /// <param name="address">
        /// The virtual address, aligned to <paramref name="sizeBytes"/>.
        /// </param>
        /// <param name="asi">
        /// The address space.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <returns>
        /// <c>false</c> when the window does not hold the address, and nothing is stored.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryStore(uint address, int asi, int sizeBytes, uint value)
        {
            int place = (int)(address >> BlockShift) & PlaceMask;
            if (!StoresOpen || _storeKeys[place] != ((address & ~InBlockMask) | (uint)asi))
            {
                return false;
            }
            Stores++;
            ref uint word = ref _words[(_storeLines[place] * WordsPerBlock) + (int)((address & InBlockMask) >> 2)];
            if (sizeBytes == 4)
            {
                word = value;
                return true;
            }
            int shift = Shift(address, sizeBytes);
            uint mask = Mask(sizeBytes) << shift;
            word = (word & ~mask) | ((value << shift) & mask);
            return true;
        }

        // Big endian: byte 0 of a word is bits 31:24.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Shift(uint address, int sizeBytes) => (4 - sizeBytes - (int)(address & 3u)) * 8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Mask(int sizeBytes) => (1u << (sizeBytes * 8)) - 1u;
    }
}
