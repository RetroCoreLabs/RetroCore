//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Network
{
    /// <summary>
    /// The frame check sequence of an Ethernet frame: the CRC-32 that a sending station puts after the
    /// data, low byte first. Shared by the Ethernet chips.
    /// </summary>
    public static class EthernetFcs
    {
        /// <summary>
        /// The number of bytes the check sequence takes at the end of a frame.
        /// </summary>
        public const int Bytes = 4;

        // The polynomial of the Ethernet specification with its bits in the order they are sent.
        private const uint Polynomial = 0xEDB88320;

        private static readonly uint[] _table = BuildTable();

        /// <summary>
        /// Computes the check sequence.
        /// </summary>
        /// <param name="frame">
        /// The frame from the destination address to the last data byte.
        /// </param>
        /// <returns>
        /// The four check bytes, the first one sent in bits 0 to 7.
        /// </returns>
        public static uint Compute(ReadOnlySpan<byte> frame)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = 0; i < frame.Length; i++)
                crc = _table[(crc ^ frame[i]) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }

        private static uint[] BuildTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) != 0 ? Polynomial : 0);
                table[i] = crc;
            }
            return table;
        }
    }
}
