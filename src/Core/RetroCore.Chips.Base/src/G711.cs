//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// The two 8-bit codes for speech of ITU-T recommendation G.711, u-law and A-law, to and from 16-bit
    /// linear samples.
    /// </summary>
    /// <remarks>
    /// u-law holds a 14-bit sample and A-law a 13-bit one (tables 1 and 2 of the recommendation); here
    /// they stand in the upper bits of the 16. A code taken apart and put together again gives the same
    /// code, except u-law 7F, the second code for zero, which comes back as FF.
    /// </remarks>
    public static class G711
    {
        // The u-law bias of 33 and the largest sample of 8158, both four times as large for 16 bits.
        private const int MuLawBias = 33 << 2;
        private const int MuLawClip = 8158 << 2;

        /// <summary>
        /// Takes a u-law code apart.
        /// </summary>
        /// <param name="code">
        /// The code as sent, with its bits inverted.
        /// </param>
        /// <returns>
        /// The sample, -32124 to 32124.
        /// </returns>
        public static short FromMuLaw(byte code)
        {
            int bits = ~code & 0xFF;
            int size = ((((bits & 0x0F) << 3) + MuLawBias) << ((bits >> 4) & 7)) - MuLawBias;
            return (short)((bits & 0x80) != 0 ? -size : size);
        }

        /// <summary>
        /// Makes the u-law code of a sample.
        /// </summary>
        /// <param name="sample">
        /// The sample.
        /// </param>
        /// <returns>
        /// The code, with its bits inverted as it is sent.
        /// </returns>
        public static byte ToMuLaw(short sample)
        {
            int sign = sample < 0 ? 0x80 : 0;
            int size = sample < 0 ? -sample : sample;
            if (size > MuLawClip)
            {
                size = MuLawClip;
            }
            size += MuLawBias;
            int segment = 7;
            while (segment > 0 && (size & (0x80 << segment)) == 0)
            {
                segment--;
            }
            return (byte)~(sign | (segment << 4) | ((size >> (segment + 3)) & 0x0F));
        }

        /// <summary>
        /// Takes an A-law code apart.
        /// </summary>
        /// <param name="code">
        /// The code as sent, with its even bits inverted.
        /// </param>
        /// <returns>
        /// The sample, -32256 to 32256.
        /// </returns>
        public static short FromALaw(byte code)
        {
            int bits = code ^ 0x55;
            int segment = (bits >> 4) & 7;
            int size = ((bits & 0x0F) << 4) + 8;
            if (segment != 0)
            {
                size = (size + 0x100) << (segment - 1);
            }
            return (short)((bits & 0x80) != 0 ? size : -size);
        }

        /// <summary>
        /// Makes the A-law code of a sample.
        /// </summary>
        /// <param name="sample">
        /// The sample.
        /// </param>
        /// <returns>
        /// The code, with its even bits inverted as it is sent.
        /// </returns>
        public static byte ToALaw(short sample)
        {
            // 13 bits with the sign; a negative one is turned over, so -1 and 0 are the two smallest steps.
            int size = sample >> 3;
            int sign = 0x80;
            if (size < 0)
            {
                size = ~size;
                sign = 0;
            }
            int segment = 7;
            while (segment > 0 && (size & (0x10 << segment)) == 0)
            {
                segment--;
            }
            int step = segment < 2 ? (size >> 1) & 0x0F : (size >> segment) & 0x0F;
            return (byte)((sign | (segment << 4) | step) ^ 0x55);
        }
    }
}
