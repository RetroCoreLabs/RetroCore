//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Am7990 LANCE Technical Manual (AMD, 1986), section 1.9.3 (ring pointers) and 1.9.4 (descriptor rings)
//

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// One descriptor ring of the Am7990: where it lies in memory, how many entries it has and which one is in turn.
    /// </summary>
    /// <remarks>
    /// An entry is four words, 8 bytes, and the ring starts on an 8-byte boundary. The chip and the host go round the
    /// ring in the same order, so the chip only keeps the number of the entry in turn.
    /// </remarks>
    internal sealed class Am7990DescriptorRing
    {
        // Where entry 0 lies. 24 bits; the lowest three are always 0.
        private uint _baseAddress;

        // The number of the entry in turn.
        private int _position;

        /// <summary>
        /// Bytes in one entry: four words.
        /// </summary>
        public const int EntryBytes = 8;

        /// <summary>
        /// Gets the memory address of the entry in turn.
        /// </summary>
        public uint Entry => AddressOf(_position);

        /// <summary>
        /// Gets the number of entries: 1, 2, 4, 8, 16, 32, 64 or 128.
        /// </summary>
        public int EntryCount { get; private set; } = 1;

        /// <summary>
        /// Gets the memory address of the entry after the one in turn; the last entry is followed by the first.
        /// </summary>
        public uint NextEntry => AddressOf(_position + 1);

        /// <summary>
        /// Moves on to the next entry.
        /// </summary>
        public void Advance()
        {
            _position = (_position + 1) & (EntryCount - 1);
        }

        /// <summary>
        /// Takes a ring pointer of the initialization block. The first entry is in turn afterwards.
        /// </summary>
        /// <param name="lowWord">
        /// Address bits 15 to 0.
        /// </param>
        /// <param name="highWord">
        /// Address bits 23 to 16 in the low byte, and the ring length as a power of two in bits 15 to 13.
        /// </param>
        public void Load(ushort lowWord, ushort highWord)
        {
            // Bits 2 to 0 "must be zeroes because the rings are aligned on quadword boundaries".
            _baseAddress = (((uint)highWord & 0xFF) << 16) | ((uint)lowWord & 0xFFF8);
            EntryCount = 1 << (highWord >> 13);
            _position = 0;
        }

        /// <summary>
        /// Forgets the ring.
        /// </summary>
        public void Clear()
        {
            Load(0, 0);
        }

        private uint AddressOf(int position)
        {
            // The chip has 24 address lines.
            return (_baseAddress + (uint)((position & (EntryCount - 1)) * EntryBytes)) & 0xFF_FFFF;
        }
    }
}
