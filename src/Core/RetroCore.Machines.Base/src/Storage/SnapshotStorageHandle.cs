//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// A writable view of a read-only image: reads come from the image, writes stay in memory
    /// and are lost when the handle is closed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The guest sees an ordinary read-write disk, and the image file is never written. This is
    /// what an emulator's "snapshot" mode gives: a test can boot an operating system that writes
    /// to its root file system and leave the image in the media root as it was. Unlike
    /// <see cref="MemfsStorageHandle"/>, the image is not loaded into memory, so it can be
    /// larger than one array; only the pages the guest writes are held.
    /// </para>
    /// <para>
    /// Written data is kept in pages of <see cref="PageSize"/> bytes. The first write to a page
    /// copies that page from the image, so a partial write keeps the bytes around it.
    /// </para>
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe, like the handles it wraps.
    /// </para>
    /// </remarks>
    public sealed class SnapshotStorageHandle : IStorageHandle
    {
        private readonly IStorageHandle _image;
        private readonly Dictionary<long, byte[]> _pages = new Dictionary<long, byte[]>();

        /// <summary>
        /// The size of one page of written data.
        /// </summary>
        public const int PageSize = 4096;

        /// <summary>
        /// Wraps an image handle.
        /// </summary>
        /// <param name="image">
        /// The handle of the image; it is only read.
        /// </param>
        public SnapshotStorageHandle(IStorageHandle image)
        {
            _image = image;
        }

        /// <summary>
        /// The handle of the image under the snapshot.
        /// </summary>
        public IStorageHandle Image => _image;

        /// <summary>
        /// How many pages the guest has written.
        /// </summary>
        public int WrittenPages => _pages.Count;

        /// <inheritdoc/>
        public string ResourcePath => _image.ResourcePath;

        /// <inheritdoc/>
        public long Size => _image.Size;

        /// <inheritdoc/>
        public bool IsReadOnly => false;

        /// <inheritdoc/>
        public byte[] ReadBlock(long position, int count)
        {
            if (position < 0 || count < 0 || position + count > Size)
            {
                throw new ArgumentOutOfRangeException(nameof(count),
                    $"Read outside the image (position={position}, count={count}, size={Size})");
            }
            byte[] buffer = new byte[count];
            ReadBlockInto(position, buffer, 0, count);
            return buffer;
        }

        /// <inheritdoc/>
        public int ReadByte(long position)
        {
            if (position < 0 || position >= Size) return -1;
            if (_pages.TryGetValue(position / PageSize, out byte[]? page))
            {
                return page[position % PageSize];
            }
            return _image.ReadByte(position);
        }

        /// <inheritdoc/>
        public void WriteByte(long position, byte value)
        {
            if (position < 0 || position >= Size)
            {
                throw new ArgumentOutOfRangeException(nameof(position), "Position out of range");
            }
            Page(position / PageSize)[position % PageSize] = value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Page by page: a written page from memory, the rest from the image.
        /// </remarks>
        public int ReadBlockInto(long position, byte[] buffer, int offset, int count)
        {
            if (position < 0) throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");
            if (position >= Size) return 0;
            int total = (int)Math.Min(count, Size - position);
            int done = 0;
            while (done < total)
            {
                long at = position + done;
                long index = at / PageSize;
                int inPage = (int)(at % PageSize);
                int n = Math.Min(total - done, PageSize - inPage);
                if (_pages.TryGetValue(index, out byte[]? page))
                {
                    Buffer.BlockCopy(page, inPage, buffer, offset + done, n);
                }
                else
                {
                    int read = _image.ReadBlockInto(at, buffer, offset + done, n);
                    if (read != n)
                    {
                        throw new InvalidOperationException($"Image read short at {at}: {read} of {n} bytes ({ResourcePath})");
                    }
                }
                done += n;
            }
            return total;
        }

        /// <inheritdoc/>
        public void WriteBlock(long position, byte[] data)
        {
            if (position < 0 || position + data.Length > Size)
            {
                throw new ArgumentOutOfRangeException(nameof(position),
                    $"Write outside the image (position={position}, count={data.Length}, size={Size})");
            }
            int done = 0;
            while (done < data.Length)
            {
                long at = position + done;
                int inPage = (int)(at % PageSize);
                int n = Math.Min(data.Length - done, PageSize - inPage);
                Buffer.BlockCopy(data, done, Page(at / PageSize), inPage, n);
                done += n;
            }
        }

        // The written copy of a page; the first time, filled from the image (the last page of an
        // image whose size is not a whole number of pages is filled as far as the image goes).
        private byte[] Page(long index)
        {
            if (_pages.TryGetValue(index, out byte[]? page)) return page;
            page = new byte[PageSize];
            long start = index * PageSize;
            int n = (int)Math.Min(PageSize, Size - start);
            int read = _image.ReadBlockInto(start, page, 0, n);
            if (read != n)
            {
                throw new InvalidOperationException($"Image read short at {start}: {read} of {n} bytes ({ResourcePath})");
            }
            _pages.Add(index, page);
            return page;
        }
    }
}
