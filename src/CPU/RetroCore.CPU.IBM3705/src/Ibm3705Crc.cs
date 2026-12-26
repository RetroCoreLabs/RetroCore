//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.IBM3705
{
    /// <summary>
    /// The cyclic redundancy check that Input X'7B' (BSC) and X'7C' (SDLC) give: the remainder
    /// in P after one more character Q (GC30-3004-6 pages 4-10 and 5-6).
    /// </summary>
    /// <remarks>
    /// <para><b>SDLC.</b> Polynomial X16+X12+X5+1. GA27-3093-2 figure B-1 (page B-2) gives the
    /// register x0 to x15 as a shift register: the data bit, low-order bit of the character
    /// first, is added to x15 and fed back. Register bit 0 (byte 0 bit 0) is x0. Nothing is
    /// preset or inverted here; the program does both.</para>
    /// <para><b>BSC.</b> Polynomial X16+X15+X2+1, CRC-16 (GA22-6864-5 page 164; GA27-3004-2
    /// page 9). No manual read states which register bit is x0 for BSC; the layout of the SDLC
    /// form is used (BUGS.md).</para>
    /// </remarks>
    public static class Ibm3705Crc
    {
        /// <summary>X16+X12+X5+1 with x15 as the low-order bit.</summary>
        private const uint SdlcFeedback = 0x8408;

        /// <summary>X16+X15+X2+1 with x15 as the low-order bit.</summary>
        private const uint BscFeedback = 0xA001;

        /// <summary>One character of the SDLC check.</summary>
        /// <param name="remainder">The remainder so far (P).</param>
        /// <param name="data">The character (Q).</param>
        /// <returns>The new remainder.</returns>
        public static ushort Sdlc(ushort remainder, byte data) => Shift(remainder, data, SdlcFeedback);

        /// <summary>One character of the BSC check.</summary>
        /// <param name="remainder">The remainder so far (P).</param>
        /// <param name="data">The character (Q).</param>
        /// <returns>The new remainder.</returns>
        public static ushort Bsc(ushort remainder, byte data) => Shift(remainder, data, BscFeedback);

        /// <summary>Shift eight data bits through the register, low-order bit first.</summary>
        private static ushort Shift(uint remainder, uint data, uint feedback)
        {
            for (int bit = 0; bit < 8; bit++)
            {
                uint sum = (remainder ^ (data >> bit)) & 1;
                remainder >>= 1;
                if (sum != 0) remainder ^= feedback;
            }

            return (ushort)remainder;
        }
    }
}
