//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// A CD image held in memory, for the CD-ROM drive tests. Every byte carries a pattern
    /// made from its block number and its place in the block, so a test can tell which
    /// block a byte came from.
    /// </summary>
    internal sealed class RamCdRomMedium : ICdRomMedium
    {
        private readonly byte[] _data;
        private readonly uint _blockCount;

        /// <summary>
        /// Make an image of <paramref name="blockCount"/> blocks filled with the pattern.
        /// </summary>
        /// <param name="blockCount">
        /// The number of 2048-byte blocks.
        /// </param>
        public RamCdRomMedium(uint blockCount)
        {
            _blockCount = blockCount;
            _data = new byte[(int)blockCount * 2048];
            for (int lba = 0; lba < (int)blockCount; lba++)
            {
                for (int i = 0; i < 2048; i++)
                {
                    _data[(lba * 2048) + i] = PatternByte((uint)lba, i);
                }
            }
        }

        /// <summary>
        /// The number of 2048-byte blocks on the disc.
        /// </summary>
        public uint BlockCount => _blockCount;

        /// <summary>
        /// The number of times a block was read, to tell a read from a cached copy.
        /// </summary>
        public int ReadCount { get; private set; }

        /// <summary>
        /// The byte the image holds at <paramref name="offset"/> of block <paramref name="lba"/>.
        /// </summary>
        /// <param name="lba">
        /// The block.
        /// </param>
        /// <param name="offset">
        /// The place in the block, 0 to 2047.
        /// </param>
        /// <returns>
        /// The pattern byte.
        /// </returns>
        public static byte PatternByte(uint lba, int offset) => (byte)((lba * 13) + (offset * 7) + (offset >> 8));

        /// <summary>
        /// Copy the 2048 bytes of one block.
        /// </summary>
        /// <param name="lba">
        /// The block, less than <see cref="BlockCount"/>.
        /// </param>
        /// <param name="destination">
        /// Where the bytes go.
        /// </param>
        public void ReadBlock(uint lba, Span<byte> destination)
        {
            if (lba >= _blockCount)
            {
                throw new ArgumentOutOfRangeException(nameof(lba));
            }
            ReadCount++;
            _data.AsSpan((int)lba * 2048, 2048).CopyTo(destination);
        }
    }
}
