//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// Handle to an opened storage resource (disk image, tape, etc.).
    /// Provides synchronous read/write operations at block level.
    ///
    /// <para>
    /// <b>SYNCHRONOUS ONLY</b> - All I/O operations are synchronous (no async/await).
    /// This allows emulation to remain synchronous across all platforms.
    /// </para>
    ///
    /// <para>
    /// <b>Block I/O Pattern:</b>
    /// Controllers read/write arbitrary byte ranges from storage.
    /// The backend handles seeking and buffering internally.
    /// </para>
    ///
    /// <para>
    /// <b>Performance:</b>
    /// - FileSystem backend: Synchronous FileStream I/O
    /// - MEMFS backend: Fast synchronous memory access (Array.Copy)
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Caller must handle synchronization.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <b>Usage Example:</b>
    /// <code>
    /// // Open handle
    /// IStorageHandle handle = backend.Open(@"E:\disks\sintran.img", readOnly: true);
    ///
    /// // Read disk block (512 bytes at sector 0)
    /// byte[] block = handle.ReadBlock(position: 0, count: 512);
    ///
    /// // Write block (if not read-only)
    /// handle.WriteBlock(position: 512, data: modifiedBlock);
    ///
    /// // Properties
    /// long size = handle.Size;           // Total size in bytes
    /// bool ro = handle.IsReadOnly;       // Read-only flag
    /// string path = handle.ResourcePath; // Original path
    /// </code>
    /// </remarks>
    public interface IStorageHandle
    {
        /// <summary>
        /// Path to the storage resource.
        /// This is the path that was passed to IStorageBackend.Open().
        /// </summary>
        /// <value>
        /// Native: Absolute file path (e.g., @"E:\disks\sintran.img")
        /// WebAssembly: Virtual path (e.g., "/disks/sintran.img")
        /// </value>
        string ResourcePath { get; }

        /// <summary>
        /// Total size of the storage resource in bytes.
        /// This is the size of the disk image, tape, or other storage medium.
        /// </summary>
        /// <value>Size in bytes (immutable after opening)</value>
        long Size { get; }

        /// <summary>
        /// Indicates if this handle is read-only.
        /// If true, WriteBlock() will throw InvalidOperationException.
        /// </summary>
        /// <value>True if read-only, false if read-write</value>
        bool IsReadOnly { get; }

        /// <summary>
        /// Read block of data from storage at specified position (synchronous operation).
        ///
        /// <para>
        /// <b>FileSystem backend:</b> Seeks to position and reads from FileStream.
        /// <b>MEMFS backend:</b> Copies from byte[] array in memory (very fast).
        /// </para>
        ///
        /// <para>
        /// <b>Performance Tip:</b>
        /// For large transfers, read entire transfer in one call rather than
        /// multiple small calls. This reduces callback overhead.
        /// </para>
        /// </summary>
        /// <param name="position">
        /// Position in bytes from start of storage (0-based).
        /// Must be within range [0, Size).
        /// </param>
        /// <param name="count">
        /// Number of bytes to read.
        /// If (position + count) exceeds Size, may throw IOException or return partial data.
        /// </param>
        /// <returns>
        /// Byte array containing read data.
        /// Array length will be exactly <paramref name="count"/> bytes.
        /// </returns>
        /// <exception cref="System.IO.IOException">
        /// I/O error reading from storage (e.g., disk error, network timeout)
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Position or count is negative, or extends beyond storage size
        /// </exception>
        /// <remarks>
        /// <b>Example:</b>
        /// <code>
        /// // Read 512-byte disk sector at LBA 10
        /// long position = 10 * 512;
        /// byte[] sector = handle.ReadBlock(position, 512);
        ///
        /// // Read word (2 bytes) at specific position
        /// byte[] wordBytes = handle.ReadBlock(position: 1000, count: 2);
        /// ushort word = (ushort)((wordBytes[0] shift-left 8) bitor wordBytes[1]);  // Big-endian
        /// </code>
        /// </remarks>
        byte[] ReadBlock(long position, int count);

        /// <summary>
        /// Read a single byte from storage at specified position.
        /// Optimized for character devices (paper tape, serial) — no byte[] allocation.
        /// </summary>
        /// <param name="position">Position in bytes from start of storage (0-based)</param>
        /// <returns>Byte value (0–255), or -1 if position is at or past end of storage</returns>
        int ReadByte(long position);

        /// <summary>
        /// Write a single byte to storage at specified position.
        /// Optimized for character devices (paper tape, serial) — no byte[] allocation.
        /// </summary>
        /// <param name="position">Position in bytes from start of storage (0-based)</param>
        /// <param name="value">Byte value to write</param>
        void WriteByte(long position, byte value);

        /// <summary>
        /// Read block of data from storage into a caller-supplied buffer (zero-copy).
        /// Avoids allocating a new byte[] — caller provides the destination buffer.
        /// </summary>
        /// <param name="position">Position in bytes from start of storage (0-based)</param>
        /// <param name="buffer">Destination buffer to read into</param>
        /// <param name="offset">Offset in destination buffer to start writing at</param>
        /// <param name="count">Number of bytes to read</param>
        /// <returns>Number of bytes actually read</returns>
        int ReadBlockInto(long position, byte[] buffer, int offset, int count);

        /// <summary>
        /// Write block of data to storage at specified position (synchronous operation).
        ///
        /// <para>
        /// <b>FileSystem backend:</b> Seeks to position and writes to FileStream, then flushes.
        /// <b>MEMFS backend:</b> Copies to byte[] array in memory (copy-on-write).
        /// </para>
        ///
        /// <para>
        /// <b>Performance Tip:</b>
        /// For large transfers, write entire transfer in one call rather than
        /// multiple small calls. This reduces callback overhead and improves performance.
        /// </para>
        /// </summary>
        /// <param name="position">
        /// Position in bytes from start of storage (0-based).
        /// Must be within range [0, Size).
        /// </param>
        /// <param name="data">
        /// Data to write. The entire array will be written.
        /// If (position + data.Length) exceeds Size, may throw IOException.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Handle is read-only (IsReadOnly == true)
        /// </exception>
        /// <exception cref="System.IO.IOException">
        /// I/O error writing to storage (e.g., disk full, write protected)
        /// </exception>
        /// <exception cref="ArgumentNullException">
        /// Data is null
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Position is negative or extends beyond storage size
        /// </exception>
        /// <remarks>
        /// <b>Example:</b>
        /// <code>
        /// // Write 512-byte sector to LBA 10
        /// long position = 10 * 512;
        /// byte[] sector = new byte[512];
        /// // ... fill sector with data ...
        /// handle.WriteBlock(position, sector);
        ///
        /// // Write word (2 bytes) at specific position
        /// ushort word = 0x1234;
        /// byte[] wordBytes = new byte[2];
        /// wordBytes[0] = (byte)((word shift-right 8) bitand 0xFF);  // High byte (big-endian)
        /// wordBytes[1] = (byte)(word bitand 0xFF);          // Low byte
        /// handle.WriteBlock(position: 1000, data: wordBytes);
        /// </code>
        /// </remarks>
        void WriteBlock(long position, byte[] data);
    }
}
