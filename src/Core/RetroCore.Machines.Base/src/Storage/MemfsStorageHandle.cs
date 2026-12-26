//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// In-memory storage handle for WebAssembly and testing.
    /// All data is stored in byte[] array, providing fast synchronous access.
    ///
    /// <para>
    /// <b>Copy-on-Write:</b>
    /// For read-write handles, the first write creates a working copy of the data.
    /// This preserves the original data and allows rollback if needed.
    /// </para>
    ///
    /// <para>
    /// <b>Performance:</b>
    /// - ReadBlock: Array.Copy from memory (very fast, ~GB/s)
    /// - WriteBlock: Array.Copy to memory (very fast, ~GB/s)
    /// - No disk I/O, no seeking overhead
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Do not share handles across threads.
    /// </para>
    /// </summary>
    public class MemfsStorageHandle : IStorageHandle, IDisposable
    {
        private byte[] _originalData;
        private byte[]? _workingCopy;
        private bool _disposed;

        /// <inheritdoc/>
        public string ResourcePath { get; }

        /// <inheritdoc/>
        public long Size { get; }

        /// <inheritdoc/>
        public bool IsReadOnly { get; }

        /// <summary>
        /// Initializes a new instance of MemfsStorageHandle.
        /// </summary>
        /// <param name="resourcePath">Virtual path to resource</param>
        /// <param name="data">Original data array (NOT copied - reference stored)</param>
        /// <param name="readOnly">Read-only flag</param>
        internal MemfsStorageHandle(string resourcePath, byte[] data, bool readOnly)
        {
            ResourcePath = resourcePath;
            _originalData = data;
            _workingCopy = null;
            Size = data.Length;
            IsReadOnly = readOnly;
            _disposed = false;
        }

        /// <inheritdoc/>
        public byte[] ReadBlock(long position, int count)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");

            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count), "Count cannot be negative");

            if (position + count > Size)
                throw new ArgumentOutOfRangeException(nameof(count),
                    $"Read would exceed storage size (position={position}, count={count}, size={Size})");

            // Read from working copy if modified, otherwise from original
            byte[] source = _workingCopy ?? _originalData;

            // Allocate buffer and copy data
            byte[] buffer = new byte[count];
            Array.Copy(source, position, buffer, 0, count);

            return buffer;
        }

        /// <inheritdoc/>
        public int ReadByte(long position)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (position < 0 || position >= Size)
                return -1;

            byte[] source = _workingCopy ?? _originalData;
            return source[position];
        }

        /// <inheritdoc/>
        public void WriteByte(long position, byte value)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (IsReadOnly)
                throw new InvalidOperationException($"Cannot write to read-only storage: {ResourcePath}");

            if (position < 0 || position >= Size)
                throw new ArgumentOutOfRangeException(nameof(position), "Position out of range");

            // Copy-on-write: Create working copy on first write
            if (_workingCopy == null)
            {
                _workingCopy = new byte[_originalData.Length];
                Array.Copy(_originalData, 0, _workingCopy, 0, _originalData.Length);

                Logger.Log($"MEMFS: Copy-on-write for {ResourcePath} ({Size} bytes)",
                    Logger.LogLevel.Device);
            }

            _workingCopy[position] = value;
        }

        /// <inheritdoc/>
        public int ReadBlockInto(long position, byte[] buffer, int offset, int count)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");

            if (position >= Size)
                return 0;

            long available = Size - position;
            if (count > available)
                count = (int)available;

            byte[] source = _workingCopy ?? _originalData;
            Array.Copy(source, position, buffer, offset, count);
            return count;
        }

        /// <inheritdoc/>
        public void WriteBlock(long position, byte[] data)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (IsReadOnly)
                throw new InvalidOperationException($"Cannot write to read-only storage: {ResourcePath}");

            if (data == null)
                throw new ArgumentNullException(nameof(data));

            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(position), "Position cannot be negative");

            if (position + data.Length > Size)
                throw new ArgumentOutOfRangeException(nameof(data),
                    $"Write would exceed storage size (position={position}, length={data.Length}, size={Size})");

            // Copy-on-write: Create working copy on first write
            if (_workingCopy == null)
            {
                _workingCopy = new byte[_originalData.Length];
                Array.Copy(_originalData, 0, _workingCopy, 0, _originalData.Length);

                Logger.Log($"MEMFS: Copy-on-write for {ResourcePath} ({Size} bytes)",
                    Logger.LogLevel.Device);
            }

            // Write to working copy
            Array.Copy(data, 0, _workingCopy, position, data.Length);
        }

        /// <summary>
        /// Get current data (working copy if modified, otherwise original).
        /// Used for saving state or downloading modified disk image.
        /// </summary>
        /// <returns>Byte array with current data</returns>
        /// <remarks>
        /// <b>WARNING:</b> Returns reference to internal array, not a copy.
        /// Do NOT modify the returned array directly.
        /// </remarks>
        public byte[] GetData()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            return _workingCopy ?? _originalData;
        }

        /// <summary>
        /// Check if handle has been modified (has working copy).
        /// </summary>
        /// <returns>True if data has been modified, false otherwise</returns>
        public bool IsModified()
        {
            return _workingCopy != null;
        }

        /// <summary>
        /// Revert all changes and discard working copy.
        /// Returns to original data state.
        /// </summary>
        public void RevertChanges()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (_workingCopy != null)
            {
                Logger.Log($"MEMFS: Reverted changes to {ResourcePath}", Logger.LogLevel.Device);
                _workingCopy = null;
            }
        }

        /// <summary>
        /// Commit changes by replacing original data with working copy.
        /// After this, changes become permanent for this backend instance.
        /// </summary>
        /// <remarks>
        /// <b>Use Case:</b> Commit modified disk image to "save" state.
        /// Subsequent opens will see the modified data.
        /// </remarks>
        public void CommitChanges()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(MemfsStorageHandle));

            if (_workingCopy != null)
            {
                _originalData = _workingCopy;
                _workingCopy = null;

                Logger.Log($"MEMFS: Committed changes to {ResourcePath}", Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Disposes the handle and releases references.
        /// </summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                // Don't dispose _originalData - it's owned by MemfsStorageBackend
                // Just release working copy reference for garbage collection
                _workingCopy = null;
                _disposed = true;
            }
        }
    }
}
