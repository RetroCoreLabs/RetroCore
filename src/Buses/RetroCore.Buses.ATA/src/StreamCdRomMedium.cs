//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// A CD image held in a stream or a file of 2048-byte blocks (an .iso image).
    /// </summary>
    /// <remarks>
    /// The stream must be readable and seekable, and its length must be a whole number of
    /// 2048-byte blocks; anything else is refused when the medium is made, so a damaged image
    /// fails at once instead of in the middle of a read. Reads go straight to the stream;
    /// nothing is cached.
    /// </remarks>
    public sealed class StreamCdRomMedium : ICdRomMedium, IDisposable
    {
        private readonly Stream _stream;
        private readonly bool _ownsStream;
        private readonly uint _blockCount;
        private bool _disposed;

        /// <summary>
        /// The size of one block of user data: 2048 bytes (SFF-8020i rev 2.6 section 8.3.2,
        /// "2048-byte user data field" of a CD-ROM data Mode 1 sector).
        /// </summary>
        public const int BlockSize = 2048;

        /// <summary>
        /// Make a medium over <paramref name="stream"/>.
        /// </summary>
        /// <param name="stream">
        /// A readable, seekable stream whose length is a whole number of 2048-byte blocks.
        /// </param>
        /// <param name="ownsStream">
        /// <c>true</c> to close the stream when this medium is disposed.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The stream cannot be read or sought, its length is not a whole number of blocks,
        /// it is empty, or it holds more blocks than a 32-bit block address can reach.
        /// </exception>
        public StreamCdRomMedium(Stream stream, bool ownsStream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (!stream.CanRead || !stream.CanSeek)
            {
                throw new ArgumentException("A CD image stream must be readable and seekable.", nameof(stream));
            }
            long length = stream.Length;
            if (length == 0 || (length % BlockSize) != 0)
            {
                throw new ArgumentException(
                    "A CD image must be a whole number of 2048-byte blocks; this one is " + length + " bytes.",
                    nameof(stream));
            }
            long blocks = length / BlockSize;
            if (blocks > uint.MaxValue)
            {
                throw new ArgumentException("A CD image cannot hold more blocks than a 32-bit block address reaches.", nameof(stream));
            }
            _stream = stream;
            _ownsStream = ownsStream;
            _blockCount = (uint)blocks;
        }

        /// <summary>
        /// The number of 2048-byte blocks in the image.
        /// </summary>
        public uint BlockCount => _blockCount;

        /// <summary>
        /// Open an image file read-only.
        /// </summary>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <returns>
        /// A medium that owns the open file and closes it when disposed.
        /// </returns>
        public static StreamCdRomMedium OpenFile(string path)
        {
            FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                return new StreamCdRomMedium(file, ownsStream: true);
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Read the 2048 bytes of user data of one block from the stream.
        /// </summary>
        /// <param name="lba">
        /// The logical block address, less than <see cref="BlockCount"/>.
        /// </param>
        /// <param name="destination">
        /// Where the bytes go; at least 2048 bytes long.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="lba"/> is not on the disc.
        /// </exception>
        public void ReadBlock(uint lba, Span<byte> destination)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (lba >= _blockCount)
            {
                throw new ArgumentOutOfRangeException(nameof(lba), lba, "The block is not on the disc.");
            }
            _stream.Position = (long)lba * BlockSize;
            _stream.ReadExactly(destination.Slice(0, BlockSize));
        }

        /// <summary>
        /// Close the stream if this medium owns it.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_ownsStream)
            {
                _stream.Dispose();
            }
        }
    }
}
