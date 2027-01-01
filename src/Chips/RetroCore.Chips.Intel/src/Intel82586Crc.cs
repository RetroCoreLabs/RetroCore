//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   DS = Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246-007
//   RM = Intel 82586 Reference Manual, Advance Information, order number 210891-002
//

namespace RetroCore.Chips.Intel
{
    /// <summary>
    /// The frame check sequence of the Intel 82586: the 32-bit Autodin II polynomial, or the 16-bit CCITT one
    /// (RM 3.2, CRC-16/CRC-32).
    /// </summary>
    /// <remarks>
    /// The register starts with all ones, takes the bits of a byte lowest first as they are on the cable, and the
    /// inverted register goes out highest bit first. After a good frame with its check sequence it holds 1D0FH or
    /// C704DD7BH (DS page 1-23).
    /// </remarks>
    internal static class Intel82586Crc
    {
        private const uint Autodin2 = 0x04C1_1DB7;
        private const uint Autodin2Good = 0xC704_DD7B;
        private const uint Ccitt = 0x1021;
        private const uint CcittGood = 0x1D0F;

        /// <summary>
        /// The register after the bytes.
        /// </summary>
        /// <param name="bytes">
        /// The bytes.
        /// </param>
        /// <param name="ccitt">
        /// True for the 16-bit CRC.
        /// </param>
        /// <returns>
        /// The register; the 16-bit one in the low half.
        /// </returns>
        public static uint Compute(ReadOnlySpan<byte> bytes, bool ccitt)
        {
            // The 16-bit register is kept in the high half, so both have their top bit at the same place.
            uint polynomial = ccitt ? Ccitt << 16 : Autodin2;
            uint register = ccitt ? 0xFFFF_0000 : 0xFFFF_FFFF;
            for (int i = 0; i < bytes.Length; i++)
            {
                uint data = bytes[i];
                for (int bit = 0; bit < 8; bit++)
                {
                    uint feedback = (register >> 31) ^ ((data >> bit) & 1);
                    register = (register << 1) ^ (polynomial & (0u - feedback));
                }
            }

            return ccitt ? register >> 16 : register;
        }

        /// <summary>
        /// Tells whether a frame with its check sequence came over well.
        /// </summary>
        /// <param name="register">
        /// The register after the whole frame.
        /// </param>
        /// <param name="ccitt">
        /// True for the 16-bit CRC.
        /// </param>
        /// <returns>
        /// True when it holds what every good frame leaves.
        /// </returns>
        public static bool IsGood(uint register, bool ccitt) => register == (ccitt ? CcittGood : Autodin2Good);

        /// <summary>
        /// Puts the check sequence behind a frame.
        /// </summary>
        /// <param name="frame">
        /// The frame and room for the check sequence.
        /// </param>
        /// <param name="length">
        /// The length of the frame without it.
        /// </param>
        /// <param name="ccitt">
        /// True for the 16-bit CRC, two bytes; false for the 32-bit one, four bytes.
        /// </param>
        public static void Append(Span<byte> frame, int length, bool ccitt)
        {
            uint rest = ~Compute(frame[..length], ccitt);
            if (ccitt) rest <<= 16;
            for (int i = length; i < frame.Length; i++)
            {
                int value = 0;
                for (int bit = 0; bit < 8; bit++)
                {
                    value |= (int)(rest >> 31) << bit;
                    rest <<= 1;
                }

                frame[i] = (byte)value;
            }
        }
    }
}
