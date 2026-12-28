//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Reads one 512-byte block of a disk image.
    /// </summary>
    /// <param name="position">Byte position in the image.</param>
    /// <param name="block">Gets the 512 bytes.</param>
    public delegate void DiskBlockReader(long position, byte[] block);

    /// <summary>
    /// Writes one 512-byte block of a disk image.
    /// </summary>
    /// <param name="position">Byte position in the image.</param>
    /// <param name="block">The 512 bytes.</param>
    public delegate void DiskBlockWriter(long position, byte[] block);

    /// <summary>
    /// A disk in one of the drives: its blocks, its write protection and its file tags.
    /// </summary>
    /// <remarks>
    /// A Macintosh disk holds 512 data bytes and 12 bytes of file tags in each sector (Inside Macintosh
    /// II-212). A plain 400K or 800K image has the data only, so the tags the Macintosh writes are kept
    /// here while the disk is in the drive and are gone when it comes out.
    /// </remarks>
    internal sealed class HostFloppyDisk
    {
        /// <summary>Data bytes in a block (Inside Macintosh II-211).</summary>
        public const int BlockBytes = 512;

        /// <summary>File tag bytes that go with a block (Inside Macintosh II-212).</summary>
        public const int TagBytes = 12;

        /// <summary>Blocks on one side of a disk: 400K (Inside Macintosh II-211).</summary>
        public const int BlocksPerSide = 800;

        private readonly DiskBlockReader _read;
        private readonly DiskBlockWriter _write;
        private readonly byte[] _tags;
        private readonly int _imageBlocks;

        /// <summary>
        /// Creates a disk on an image.
        /// </summary>
        /// <param name="blocks">Number of 512-byte blocks in the image.</param>
        /// <param name="isWriteProtected">Whether the disk's write-protect tab is open.</param>
        /// <param name="read">Reads a block of the image.</param>
        /// <param name="write">Writes a block of the image.</param>
        public HostFloppyDisk(int blocks, bool isWriteProtected, DiskBlockReader read, DiskBlockWriter write)
        {
            _imageBlocks = blocks;
            BlockCount = blocks;
            IsWriteProtected = isWriteProtected;
            _read = read;
            _write = write;
            _tags = new byte[blocks * TagBytes];
        }

        /// <summary>
        /// Blocks the Macintosh can reach: all of the image, or one side after a one-sided format.
        /// </summary>
        public int BlockCount { get; private set; }

        /// <summary>
        /// Whether the disk may not be written.
        /// </summary>
        public bool IsWriteProtected { get; }

        /// <summary>
        /// Whether both sides are in use.
        /// </summary>
        public bool IsTwoSided => BlockCount > BlocksPerSide;

        /// <summary>
        /// Reads a block.
        /// </summary>
        /// <param name="block">The block number.</param>
        /// <param name="data">Gets the 512 bytes.</param>
        public void Read(int block, byte[] data) => _read((long)block * BlockBytes, data);

        /// <summary>
        /// Writes a block.
        /// </summary>
        /// <param name="block">The block number.</param>
        /// <param name="data">The 512 bytes.</param>
        public void Write(int block, byte[] data) => _write((long)block * BlockBytes, data);

        /// <summary>
        /// The file tags of a block.
        /// </summary>
        /// <param name="block">The block number.</param>
        /// <returns>The 12 bytes, to read or to change.</returns>
        public Span<byte> Tags(int block) => _tags.AsSpan(block * TagBytes, TagBytes);

        /// <summary>
        /// Formats the disk: every block is cleared and the disk gets one side or two.
        /// </summary>
        /// <param name="twoSided">Whether to use both sides.</param>
        /// <returns>
        /// False when the image has no room for a second side; the disk is unchanged then.
        /// </returns>
        /// <remarks>
        /// What the real driver leaves in the data fields is not in the documents; zeros are written
        /// here. The image keeps its length: an 800K image with a one-sided format is a two-sided disk
        /// again the next time it is put in.
        /// </remarks>
        public bool Format(bool twoSided)
        {
            if (twoSided && _imageBlocks <= BlocksPerSide) return false;
            int blocks = twoSided ? _imageBlocks : Math.Min(_imageBlocks, BlocksPerSide);
            byte[] empty = new byte[BlockBytes];
            for (int block = 0; block < blocks; block++) Write(block, empty);
            Array.Clear(_tags, 0, _tags.Length);
            BlockCount = blocks;
            return true;
        }
    }
}
