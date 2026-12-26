//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Reader for the <c>.tap</c> tape format: a flat sequence of blocks, each a
    /// little-endian 16-bit length followed by that many bytes. The block bytes are
    /// the on-tape data (flag byte + payload + parity byte) the ROM loader expects.
    /// </summary>
    public static class TapImage
    {
        /// <summary>
        /// Parse a <c>.tap</c> image into its blocks. Trailing garbage (a truncated
        /// final length/block) is ignored rather than throwing, matching how real
        /// loaders simply stop at the end of tape.
        /// </summary>
        /// <param name="data">Raw <c>.tap</c> file bytes.</param>
        /// <returns>One byte array per block, in tape order. Empty when nothing parses.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="data"/> is null.</exception>
        public static byte[][] Parse(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            List<byte[]> blocks = new List<byte[]>();
            int pos = 0;
            while (pos + 2 <= data.Length)
            {
                int len = data[pos] | (data[pos + 1] << 8);
                pos += 2;
                if (len == 0 || pos + len > data.Length) break;   // end / truncated

                byte[] block = new byte[len];
                Array.Copy(data, pos, block, 0, len);
                blocks.Add(block);
                pos += len;
            }
            return blocks.ToArray();
        }

        /// <summary>
        /// Build a single standard tape block (flag + payload + XOR parity) wrapped
        /// with its 16-bit length prefix — the on-disk <c>.tap</c> representation of
        /// one block. Useful for tests and for a future SAVE path.
        /// </summary>
        /// <param name="flag">Block flag: <c>0x00</c> for a header, <c>0xFF</c> for data.</param>
        /// <param name="payload">The block payload (without flag or parity).</param>
        /// <returns>The length-prefixed block bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="payload"/> is null.</exception>
        public static byte[] BuildBlock(byte flag, byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));

            int bodyLen = payload.Length + 2;           // flag + payload + parity
            byte[] result = new byte[2 + bodyLen];
            result[0] = (byte)(bodyLen & 0xFF);
            result[1] = (byte)((bodyLen >> 8) & 0xFF);
            result[2] = flag;
            byte parity = flag;
            for (int i = 0; i < payload.Length; i++)
            {
                result[3 + i] = payload[i];
                parity ^= payload[i];
            }
            result[2 + bodyLen - 1] = parity;
            return result;
        }
    }
}
