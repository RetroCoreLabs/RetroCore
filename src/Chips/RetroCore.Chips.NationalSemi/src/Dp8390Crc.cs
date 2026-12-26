//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.NationalSemi
{
    /// <summary>
    /// The DP8390's CRC generator: the AUTODIN II polynomial of IEEE 802.3 (data sheet page 3,
    /// "FCS FIELD": x32 + x26 + x23 + x22 + x16 + x12 + x11 + x10 + x8 + x7 + x5 + x4 + x2 + x + 1).
    /// </summary>
    /// <remarks>
    /// <para>The generator is a 32-bit shift register that starts at all ones and takes each byte
    /// least significant bit first, as the bits go onto the wire (page 12: "bits within each byte
    /// will be transmitted least significant bit first"). The frame check sequence on the wire is
    /// the register complemented; written here in the reflected form, the bytes are the low byte
    /// of the complement first.</para>
    /// <para>The multicast filter uses the same register (page 28, "MULTICAST ADDRESS
    /// REGISTERS"): all destination addresses are fed through the CRC logic, and as the last bit
    /// of the destination address enters, the 6 most significant bits of the generator are
    /// latched and pick one of 64 filter bits.</para>
    /// </remarks>
    internal static class Dp8390Crc
    {
        // The polynomial, most significant bit first (x31 is bit 31; x32 is implied).
        private const uint Polynomial = 0x04C11DB7;

        /// <summary>
        /// Gets the frame check sequence of a frame, as the four bytes in wire order.
        /// </summary>
        /// <param name="data">
        /// The frame from the destination address to the end of the data.
        /// </param>
        /// <returns>
        /// The four FCS bytes, packed with the first byte on the wire in bits 7-0.
        /// </returns>
        public static uint FrameCheck(ReadOnlySpan<byte> data)
        {
            uint register = Shift(0xFFFFFFFF, data);
            // The register holds x31 in bit 31; the wire takes x31 first, as the least
            // significant bit of the first FCS byte, so the complement is bit-reversed.
            return ReverseBits(~register);
        }

        /// <summary>
        /// Gets the multicast filter bit a destination address hashes to.
        /// </summary>
        /// <param name="destination">
        /// The six destination address bytes.
        /// </param>
        /// <returns>
        /// The filter bit, 0 to 63 (FB0 to FB63, page 29).
        /// </returns>
        public static int MulticastHash(ReadOnlySpan<byte> destination)
        {
            uint register = Shift(0xFFFFFFFF, destination.Slice(0, 6));
            return (int)(register >> 26);
        }

        // Runs bytes through the shift register, each least significant bit first.
        private static uint Shift(uint register, ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++)
            {
                uint b = data[i];
                for (int bit = 0; bit < 8; bit++)
                {
                    uint feedback = (register >> 31) ^ ((b >> bit) & 1u);
                    register <<= 1;
                    if (feedback != 0)
                    {
                        register ^= Polynomial;
                    }
                }
            }
            return register;
        }

        // Reverses the 32 bits of a word.
        private static uint ReverseBits(uint value)
        {
            uint result = 0;
            for (int i = 0; i < 32; i++)
            {
                result = (result << 1) | (value & 1u);
                value >>= 1;
            }
            return result;
        }
    }
}
