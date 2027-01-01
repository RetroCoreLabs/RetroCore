//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The chip's own store for one row of the video matrix: 40 places of 12 bits, the character pointer in bits 7-0 and
    /// the colour in bits 11-8 ([B] 3.7.2, 3.7.3).
    /// </summary>
    internal sealed class Vic2CharacterPointers
    {
        private readonly ushort[] _store = new ushort[Places];

        // VMLI has 6 bits, so there are places for all it can hold. A line fills and reads 40 of them.
        private const int Places = 64;

        /// <summary>
        /// Clears the store.
        /// </summary>
        internal void Reset()
        {
            System.Array.Clear(_store);
        }

        /// <summary>
        /// Gives a pointer and its colour.
        /// </summary>
        /// <param name="place">
        /// VMLI.
        /// </param>
        /// <returns>
        /// 12 bits.
        /// </returns>
        internal int Read(int place) => _store[place & (Places - 1)];

        /// <summary>
        /// Keeps a pointer and its colour.
        /// </summary>
        /// <param name="place">
        /// VMLI.
        /// </param>
        /// <param name="value">
        /// 12 bits.
        /// </param>
        internal void Write(int place, int value)
        {
            _store[place & (Places - 1)] = (ushort)(value & 0xFFF);
        }
    }
}
