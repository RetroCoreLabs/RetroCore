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
    /// Instruction words a CPU may take without asking its memory path again: the 32-byte block of
    /// the last fetch, or of the last fetches, as long as fetching it again gives the same words and
    /// changes nothing else in the machine.
    /// </summary>
    /// <remarks>
    /// Most fetches come from the block of the fetch before, and asking the MMU and the instruction
    /// cache for each of them is a large part of what an instruction costs the host. The memory path
    /// opens the window after a fetch that hit its cache, and whoever changes a translation, a tag or
    /// a cache mode closes it. The words are the cache's own array, so a word written there is seen.
    /// A CPU that makes host code from a block keeps the code for the block's place in
    /// <see cref="Translations"/>; so whoever writes a word in the array of a window that holds many
    /// blocks closes the window too, or that code goes on running the old word.
    /// </remarks>
    public sealed class InstructionWindow
    {
        private const uint WordMask = 0x1C;
        // Both address bits below a word set: no aligned instruction address gives this key.
        private const uint NoBlock = 0x1F;

        /// <summary>
        /// How many blocks a window holds that was made for many: those of 32 bytes in a 4 KB page.
        /// The place of an address is its bits 11:5.
        /// </summary>
        public const int BlocksPerPage = 128;

        private readonly uint[] _keys;
        private readonly int[] _firsts;
        private readonly uint _placeMask;
        private readonly long[] _translations;
        private long _noTranslation;
        private uint[] _words = System.Array.Empty<uint>();
        private bool _open;

        /// <summary>
        /// The fetches answered so far.
        /// </summary>
        public long Fetches;

        /// <summary>
        /// Which words of the block the fetches took, three bits each, the last one lowest. All of
        /// them are of the block the window was opened on last, when it holds one block. For an MMU
        /// that keeps a record of the last accesses.
        /// </summary>
        public uint RecentWords;

        /// <summary>
        /// Creates a closed window.
        /// </summary>
        /// <param name="manyBlocks">
        /// <c>true</c> to hold one block for each place of a 4 KB page, so that a loop over several
        /// blocks stays in the window. <c>false</c> to hold only the block opened last, for a memory
        /// path that has to see every change of block (microSPARC).
        /// </param>
        public InstructionWindow(bool manyBlocks = false)
        {
            int places = manyBlocks ? BlocksPerPage : 1;
            // Pinned, because generated code finds them by their address.
            _keys = System.GC.AllocateArray<uint>(places, pinned: true);
            _translations = System.GC.AllocateArray<long>(places, pinned: true);
            _firsts = new int[places];
            _placeMask = (uint)places - 1u;
            System.Array.Fill(_keys, NoBlock);
        }

        /// <summary>
        /// The block each place holds: its virtual address, with bit 2 set for supervisor mode
        /// (<see cref="Key"/>), or a value no instruction address gives. The array never moves in
        /// memory.
        /// </summary>
        public uint[] Keys => _keys;

        /// <summary>
        /// One value for each place, for a CPU that makes host code from the blocks: what it knows of
        /// the block's code. It goes back to <see cref="NoTranslation"/> each time a block is put in
        /// the place. The array never moves in memory.
        /// </summary>
        public long[] Translations => _translations;

        /// <summary>
        /// What <see cref="Translations"/> holds for a block nothing is known of yet. Setting it sets
        /// every place to it.
        /// </summary>
        public long NoTranslation
        {
            get => _noTranslation;
            set
            {
                _noTranslation = value;
                System.Array.Fill(_translations, value);
            }
        }

        /// <summary>
        /// The eight words of the block a place holds.
        /// </summary>
        /// <param name="place">
        /// The place; its key must be that of a block.
        /// </param>
        /// <returns>
        /// The words.
        /// </returns>
        public System.ReadOnlySpan<uint> Block(int place) => new System.ReadOnlySpan<uint>(_words, _firsts[place], 8);

        /// <summary>
        /// Takes one instruction from the window.
        /// </summary>
        /// <param name="address">
        /// The virtual address.
        /// </param>
        /// <param name="supervisor">
        /// 1 for a fetch in supervisor mode, 0 in user mode.
        /// </param>
        /// <param name="instruction">
        /// The instruction word.
        /// </param>
        /// <returns>
        /// <c>false</c> when the window does not hold the address: the memory path answers.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryFetch(uint address, uint supervisor, out uint instruction)
        {
            int place = (int)((address >> 5) & _placeMask);
            if (_keys[place] != Key(address, supervisor))
            {
                instruction = 0;
                return false;
            }
            Fetches++;
            uint word = (address & WordMask) >> 2;
            RecentWords = (RecentWords << 3) | word;
            instruction = _words[_firsts[place] + (int)word];
            return true;
        }

        /// <summary>
        /// Opens the window on a block. The blocks held before stay, but for one in the same place, or
        /// all of them when this one is in another array.
        /// </summary>
        /// <param name="address">
        /// A virtual address in the block.
        /// </param>
        /// <param name="supervisor">
        /// 1 for fetches in supervisor mode, 0 in user mode.
        /// </param>
        /// <param name="words">
        /// The array that holds the block.
        /// </param>
        /// <param name="first">
        /// The index of the block's first word.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Open(uint address, uint supervisor, uint[] words, int first)
        {
            if (!ReferenceEquals(words, _words))
            {
                Close();
                _words = words;
            }
            int place = (int)((address >> 5) & _placeMask);
            _keys[place] = Key(address & ~3u, supervisor);
            _firsts[place] = first;
            _translations[place] = _noTranslation;
            _open = true;
        }

        /// <summary>
        /// Closes the window for all blocks: the next fetch asks the memory path.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Close()
        {
            if (_open)
            {
                System.Array.Fill(_keys, NoBlock);
                _open = false;
            }
        }

        /// <summary>
        /// Closes the window for the block of one place; the other blocks stay.
        /// </summary>
        /// <param name="place">
        /// The place, address bits 11:5.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Close(int place)
        {
            _keys[place] = NoBlock;
        }

        /// <summary>
        /// The value <see cref="Keys"/> holds for the block of an address.
        /// </summary>
        /// <param name="address">
        /// An instruction address in the block.
        /// </param>
        /// <param name="supervisor">
        /// 1 for supervisor mode, 0 for user mode.
        /// </param>
        /// <returns>
        /// The key.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint Key(uint address, uint supervisor)
        {
            return (address & ~WordMask) | (supervisor << 2);
        }
    }
}
