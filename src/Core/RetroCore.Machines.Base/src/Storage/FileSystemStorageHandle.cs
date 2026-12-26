//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// File system storage handle for native platforms.
    /// Wraps a FileStream and provides synchronous block I/O.
    ///
    /// <para>
    /// <b>Performance:</b>
    /// - Uses synchronous FileStream.Read/Write operations
    /// - Seeks to position before each read/write
    /// - Flushes after each write to ensure data consistency
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Do not share handles across threads.
    /// </para>
    /// </summary>
    public class FileSystemStorageHandle : IStorageHandle, IDisposable
    {
        private FileStream? _fileStream;
        private bool _disposed;

        /// <inheritdoc/>
        public string ResourcePath { get; }

        /// <inheritdoc/>
        public long Size { get; }

        /// <inheritdoc/>
        public bool IsReadOnly { get; }

        /// <summary>
        /// Initializes a new instance of FileSystemStorageHandle.
        /// </summary>
        /// <param name="resourcePath">Path to file</param>
        /// <param name="fileStream">Opened FileStream</param>
        /// <param name="readOnly">Read-only flag</param>
        internal FileSystemStorageHandle(string resourcePath, FileStream? fileStream, bool readOnly)
        {
            ResourcePath = resourcePath;
            _fileStream = fileStream;
            Size = fileStream?.Length ?? 0;
            IsReadOnly = readOnly;
            _disposed = false;
        }

        /// <summary>
        /// Opens a handle that shows only the first <paramref name="size"/> bytes of the file: the disk bytes of
        /// a fixed VHD, in front of its 512-byte trailer. Reads and writes past that point are refused like
        /// reads and writes past the end of a raw image, so the guest can never overwrite the trailer.
        /// </summary>
        /// <param name="resourcePath">
        /// The file path.
        /// </param>
        /// <param name="fileStream">
        /// The open file.
        /// </param>
        /// <param name="readOnly">
        /// Whether writes are refused.
        /// </param>
        /// <param name="size">
        /// How many bytes from the start of the file the handle shows; at most the file length.
        /// </param>
        internal FileSystemStorageHandle(string resourcePath, FileStream fileStream, bool readOnly, long size)
            : this(resourcePath, fileStream, readOnly)
        {
            if (size < 0 || size > fileStream.Length) throw new ArgumentOutOfRangeException(nameof(size));
            Size = size;
        }

        /// <inheritdoc/>
        public byte[] ReadBlock(long position, int count)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(FileSystemStorageHandle));

            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");

            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count cannot be negative");

            if (position + count > Size)
                throw new ArgumentOutOfRangeException(nameof(count),
                    $"Read would exceed file size (position={position}, count={count}, size={Size})");

            try
            {
                // Seek to position
                _fileStream!.Seek(position, SeekOrigin.Begin);

                // Read data
                byte[] buffer = new byte[count];
                int bytesRead = _fileStream!.Read(buffer, 0, count);

                if (bytesRead != count)
                    throw new IOException($"Read {bytesRead} bytes, expected {count} bytes");

                return buffer;
            }
            catch (IOException ex)
            {
                throw new IOException($"I/O error reading from {Path.GetFileName(ResourcePath)} at position {position}", ex);
            }
        }

        /// <inheritdoc/>
        public int ReadByte(long position)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(FileSystemStorageHandle));

            if (position < 0 || position >= Size)
                return -1;

            _fileStream!.Seek(position, SeekOrigin.Begin);
            return _fileStream!.ReadByte();
        }

        /// <inheritdoc/>
        public void WriteByte(long position, byte value)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(FileSystemStorageHandle));

            if (IsReadOnly)
                throw new InvalidOperationException($"Cannot write to read-only storage: {Path.GetFileName(ResourcePath)}");

            if (position < 0 || position >= Size)
                throw new ArgumentOutOfRangeException(nameof(position), "Position out of range");

            _fileStream!.Seek(position, SeekOrigin.Begin);
            _fileStream!.WriteByte(value);
            _fileStream!.Flush();
        }

        /// <inheritdoc/>
        public int ReadBlockInto(long position, byte[] buffer, int offset, int count)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(FileSystemStorageHandle));

            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");

            if (position >= Size)
                return 0;

            long available = Size - position;
            if (count > available)
                count = (int)available;

            _fileStream!.Seek(position, SeekOrigin.Begin);
            return _fileStream!.Read(buffer, offset, count);
        }

        /// <inheritdoc/>
        public void WriteBlock(long position, byte[] data)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(FileSystemStorageHandle));

            if (IsReadOnly)
                throw new InvalidOperationException($"Cannot write to read-only storage: {Path.GetFileName(ResourcePath)}");

            if (data == null)
                throw new ArgumentNullException(nameof(data));

            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");

            if (position + data.Length > Size)
                throw new ArgumentOutOfRangeException(nameof(data),
                    $"Write would exceed file size (position={position}, length={data.Length}, size={Size})");

            try
            {
                // Seek to position
                _fileStream!.Seek(position, SeekOrigin.Begin);

                // Write data
                _fileStream!.Write(data, 0, data.Length);

                // Flush to ensure data is written to disk
                _fileStream!.Flush();
            }
            catch (IOException ex)
            {
                throw new IOException($"I/O error writing to {Path.GetFileName(ResourcePath)} at position {position}", ex);
            }
        }

        /// <summary>
        /// Disposes the handle and closes the underlying FileStream.
        /// </summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                if (_fileStream != null)
                {
                    _fileStream!.Flush();
                    _fileStream!.Dispose();
                    _fileStream = null;
                }

                _disposed = true;
            }
        }
    }
}
