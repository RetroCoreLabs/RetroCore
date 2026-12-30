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
    /// </remarks>
    public sealed class InstructionWindow
    {
        private const uint WordMask = 0x1C;
        // Both address bits below a word set: no aligned instruction address gives this key.
        private const uint NoBlock = 0x1F;

        private const int BlocksPerPage = 128;                // of 32 bytes in 4 KB

        private readonly uint[] _keys;
        private readonly int[] _firsts;
        private readonly uint _placeMask;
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
            _keys = new uint[places];
            _firsts = new int[places];
            _placeMask = (uint)places - 1u;
            System.Array.Fill(_keys, NoBlock);
        }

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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Key(uint address, uint supervisor)
        {
            return (address & ~WordMask) | (supervisor << 2);
        }
    }
}
