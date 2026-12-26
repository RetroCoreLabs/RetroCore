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
    /// Universal storage backend interface for device controller I/O.
    /// Abstracts file system, in-memory (MEMFS), and other storage backends.
    ///
    /// <para>
    /// <b>SYNCHRONOUS ONLY</b> - All operations are synchronous (no async/await).
    /// This design allows emulation to remain synchronous while supporting both
    /// native platforms (FileSystem) and WebAssembly (MEMFS with pre-loaded data).
    /// </para>
    ///
    /// <para>
    /// <b>Design Pattern:</b>
    /// - Native platforms: Direct file I/O using FileStream (synchronous)
    /// - WebAssembly: Pre-load entire disk images into memory, then synchronous access
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> Implementations are NOT thread-safe. Caller must handle synchronization.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <b>Usage Example:</b>
    /// <code>
    /// // Create backend
    /// IStorageBackend backend = new FileSystemStorageBackend();
    ///
    /// // Open disk image
    /// IStorageHandle handle = backend.Open(@"E:\disks\sintran.img", readOnly: true);
    ///
    /// // Read block
    /// byte[] data = handle.ReadBlock(position: 0, count: 512);
    ///
    /// // Close handle
    /// backend.Close(handle);
    /// </code>
    /// </remarks>
    public interface IStorageBackend
    {
        /// <summary>
        /// Open a storage resource and return a handle (synchronous operation).
        ///
        /// <para>
        /// For native platforms: Opens FileStream to disk image file.
        /// For WebAssembly: Resource must already be pre-loaded into memory via PreloadFile().
        /// </para>
        /// </summary>
        /// <param name="resourcePath">
        /// Path to storage resource.
        /// Native: Absolute file path (e.g., @"E:\disks\sintran.img")
        /// WebAssembly: Virtual path (e.g., "/disks/sintran.img")
        /// </param>
        /// <param name="readOnly">
        /// If true, opens resource in read-only mode.
        /// Write operations will throw InvalidOperationException.
        /// </param>
        /// <returns>Handle to opened storage resource</returns>
        /// <exception cref="System.IO.FileNotFoundException">
        /// Resource not found or not pre-loaded (WebAssembly)
        /// </exception>
        /// <exception cref="System.IO.IOException">
        /// I/O error opening resource
        /// </exception>
        /// <exception cref="UnauthorizedAccessException">
        /// Permission denied accessing resource
        /// </exception>
        IStorageHandle Open(string resourcePath, bool readOnly);

        /// <summary>
        /// Check if storage resource exists (synchronous operation).
        ///
        /// <para>
        /// For native platforms: Checks if file exists on file system.
        /// For WebAssembly: Checks if resource has been pre-loaded into MEMFS.
        /// </para>
        /// </summary>
        /// <param name="resourcePath">Path to storage resource</param>
        /// <returns>True if resource exists, false otherwise</returns>
        bool Exists(string resourcePath);

        /// <summary>
        /// Get size of storage resource in bytes (synchronous operation).
        /// </summary>
        /// <param name="resourcePath">Path to storage resource</param>
        /// <returns>Size in bytes</returns>
        /// <exception cref="System.IO.FileNotFoundException">
        /// Resource not found
        /// </exception>
        long GetSize(string resourcePath);

        /// <summary>
        /// Close and dispose storage handle (synchronous operation).
        ///
        /// <para>
        /// For native platforms: Closes FileStream and releases file handle.
        /// For WebAssembly: Releases memory reference (garbage collection).
        /// </para>
        /// </summary>
        /// <param name="handle">Handle to close (obtained from Open())</param>
        void Close(IStorageHandle handle);
    }
}
