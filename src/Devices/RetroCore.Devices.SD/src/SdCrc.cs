//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.SD
{
    /// <summary>
    /// The two checksums of the SD card protocol.
    /// </summary>
    /// <remarks>
    /// SD Physical Layer Simplified Specification, "Cyclic Redundancy Codes (CRC)": commands, the CID and the CSD
    /// carry a CRC7 with generator x^7 + x^3 + 1; data blocks carry a CRC16 with generator x^16 + x^12 + x^5 + 1
    /// (CRC-CCITT), both starting from zero and both computed most significant bit first.
    /// </remarks>
    public static class SdCrc
    {
        /// <summary>
        /// Computes the 7-bit CRC of a run of bytes.
        /// </summary>
        /// <param name="data">
        /// The bytes, first byte first.
        /// </param>
        /// <returns>
        /// The CRC in the low 7 bits. A command or register stores it moved up one bit, with bit 0 set to 1 (the end bit).
        /// </returns>
        public static byte Crc7(ReadOnlySpan<byte> data)
        {
            int crc = 0;
            for (int i = 0; i < data.Length; i++)
            {
                int b = data[i];
                for (int bit = 7; bit >= 0; bit--)
                {
                    int inBit = (b >> bit) & 1;
                    int top = (crc >> 6) & 1;
                    crc = (crc << 1) & 0x7F;
                    if ((inBit ^ top) != 0)
                    {
                        crc ^= 0x09; // x^3 + 1
                    }
                }
            }

            return (byte)crc;
        }

        /// <summary>
        /// Computes the 16-bit CRC of a data block.
        /// </summary>
        /// <param name="data">
        /// The block, first byte first.
        /// </param>
        /// <returns>
        /// The CRC, sent high byte first after the block.
        /// </returns>
        public static ushort Crc16(ReadOnlySpan<byte> data)
        {
            int crc = 0;
            for (int i = 0; i < data.Length; i++)
            {
                crc ^= data[i] << 8;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) : (crc << 1);
                }

                crc &= 0xFFFF;
            }

            return (ushort)crc;
        }
    }
}
