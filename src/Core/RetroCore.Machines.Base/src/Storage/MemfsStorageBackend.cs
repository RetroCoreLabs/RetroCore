//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// In-memory storage backend for WebAssembly and testing.
    /// All disk images MUST be pre-loaded into memory before opening.
    ///
    /// <para>
    /// <b>WebAssembly Workflow:</b>
    /// 1. Download disk images from HTTP/CDN (UI level, can be async)
    /// 2. Call PreloadFile() to store in memory (synchronous)
    /// 3. Call Open() to get handle (synchronous - data already in memory)
    /// 4. Emulation runs with synchronous ReadBlock/WriteBlock (fast memory access)
    /// </para>
    ///
    /// <para>
    /// <b>Memory Usage:</b>
    /// All disk images are stored in memory. For large disk images (>100MB),
    /// ensure browser/platform has sufficient memory.
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Create separate instances per thread.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <b>Usage Example (WebAssembly):</b>
    /// <code>
    /// // Create backend
    /// var memfs = new MemfsStorageBackend();
    ///
    /// // Download and pre-load disk image (UI level - can be async)
    /// using (var http = new HttpClient())
    /// {
    ///     byte[] diskData = await http.GetByteArrayAsync("https://cdn.../sintran.img");
    ///     memfs.PreloadFile("/disks/sintran.img", diskData);
    /// }
    ///
    /// // Open handle (synchronous - data already in memory)
    /// IStorageHandle handle = memfs.Open("/disks/sintran.img", readOnly: true);
    ///
    /// // Emulation runs synchronously
    /// byte[] block = handle.ReadBlock(0, 512);  // Fast synchronous memory access
    /// </code>
    /// </remarks>
    public class MemfsStorageBackend : IStorageBackend
    {
        private Dictionary<string, byte[]> _memfs;

        /// <summary>
        /// Initializes a new instance of MemfsStorageBackend.
        /// </summary>
        public MemfsStorageBackend()
        {
            _memfs = new Dictionary<string, byte[]>();
        }

        /// <summary>
        /// Pre-load file data into memory.
        /// Call this BEFORE opening the file.
        ///
        /// <para>
        /// <b>For WebAssembly:</b>
        /// Download disk images from HTTP/CDN first, then call this method
        /// to store them in memory. After this, Open() can be called synchronously.
        /// </para>
        /// </summary>
        /// <param name="resourcePath">
        /// Virtual path to resource (e.g., "/disks/sintran.img").
        /// This path will be used in subsequent Open() calls.
        /// </param>
        /// <param name="data">
        /// Complete file data. This array will be stored in memory.
        /// For large files, ensure sufficient memory is available.
        /// </param>
        /// <remarks>
        /// <b>Example:</b>
        /// <code>
        /// // Download from CDN (async at UI level)
        /// byte[] diskData = await httpClient.GetByteArrayAsync("https://cdn.../disk.img");
        ///
        /// // Pre-load into MEMFS (synchronous)
        /// memfs.PreloadFile("/disks/disk.img", diskData);
        ///
        /// // Now Open() will work synchronously
        /// var handle = memfs.Open("/disks/disk.img", readOnly: true);
        /// </code>
        /// </remarks>
        public void PreloadFile(string resourcePath, byte[] data)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            if (string.IsNullOrWhiteSpace(resourcePath))
                throw new ArgumentException("Resource path cannot be null or empty", nameof(resourcePath));

            _memfs[resourcePath] = data;

            Logger.Log($"MEMFS: Preloaded {resourcePath} ({data.Length} bytes, {data.Length / 1024 / 1024} MB)",
                Logger.LogLevel.Device);
        }

        /// <summary>
        /// Open file from MEMFS (synchronous operation).
        /// File MUST have been pre-loaded via PreloadFile() first.
        /// </summary>
        /// <param name="resourcePath">
        /// Virtual path to resource (e.g., "/disks/sintran.img").
        /// Must match path used in PreloadFile().
        /// </param>
        /// <param name="readOnly">If true, handle will be read-only</param>
        /// <returns>Handle to opened storage</returns>
        /// <exception cref="FileNotFoundException">
        /// File not found in MEMFS. Call PreloadFile() first.
        /// </exception>
        public IStorageHandle Open(string resourcePath, bool readOnly)
        {
            if (!_memfs.ContainsKey(resourcePath))
            {
                Logger.Log($"MEMFS: File not preloaded: {resourcePath}. Call PreloadFile() first.", Logger.LogLevel.Error);
                throw new FileNotFoundException(
                    $"MEMFS: File '{resourcePath}' not preloaded. Call PreloadFile() first.",
                    resourcePath);
            }

            byte[] data = _memfs[resourcePath];
            MemfsStorageHandle handle = new MemfsStorageHandle(resourcePath, data, readOnly);

            Logger.Log($"MEMFS: Opened {resourcePath} ({data.Length} bytes, {(readOnly ? "R/O" : "R/W")})",
                Logger.LogLevel.Device);

            return handle;
        }

        /// <summary>
        /// Check if file has been preloaded into MEMFS (synchronous operation).
        /// </summary>
        /// <param name="resourcePath">Virtual path to resource</param>
        /// <returns>True if file is preloaded, false otherwise</returns>
        public bool Exists(string resourcePath)
        {
            return _memfs.ContainsKey(resourcePath);
        }

        /// <summary>
        /// Get size of preloaded file in bytes (synchronous operation).
        /// </summary>
        /// <param name="resourcePath">Virtual path to resource</param>
        /// <returns>Size in bytes</returns>
        /// <exception cref="FileNotFoundException">File not preloaded</exception>
        public long GetSize(string resourcePath)
        {
            if (!_memfs.ContainsKey(resourcePath))
                throw new FileNotFoundException($"MEMFS: File '{resourcePath}' not preloaded");

            return _memfs[resourcePath].Length;
        }

        /// <summary>
        /// Close handle (synchronous operation).
        /// For MEMFS, this just releases the handle reference.
        /// Original data remains in memory until backend is disposed.
        /// </summary>
        /// <param name="handle">Handle to close</param>
        public void Close(IStorageHandle handle)
        {
            if (handle is MemfsStorageHandle memHandle)
            {
                Logger.Log($"MEMFS: Closed {memHandle.ResourcePath}", Logger.LogLevel.Device);
                memHandle.Dispose();
            }
        }

        /// <summary>
        /// Remove file from MEMFS and free memory.
        /// </summary>
        /// <param name="resourcePath">Virtual path to resource</param>
        /// <returns>True if file was removed, false if not found</returns>
        public bool RemoveFile(string resourcePath)
        {
            if (_memfs.ContainsKey(resourcePath))
            {
                _memfs.Remove(resourcePath);
                Logger.Log($"MEMFS: Removed {resourcePath}", Logger.LogLevel.Device);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Get list of all preloaded files.
        /// </summary>
        /// <returns>Array of virtual paths</returns>
        public string[] GetPreloadedFiles()
        {
            string[] files = new string[_memfs.Count];
            int index = 0;

            Dictionary<string, byte[]>.KeyCollection keys = _memfs.Keys;
            foreach (string key in keys)
            {
                files[index] = key;
                index++;
            }

            return files;
        }

        /// <summary>
        /// Clear all preloaded files and free memory.
        /// </summary>
        public void Clear()
        {
            _memfs.Clear();
            Logger.Log("MEMFS: Cleared all files", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Get total memory usage in bytes.
        /// </summary>
        /// <returns>Total bytes of all preloaded files</returns>
        public long GetTotalMemoryUsage()
        {
            long total = 0;

            Dictionary<string, byte[]>.ValueCollection values = _memfs.Values;
            foreach (byte[] data in values)
            {
                total += data.Length;
            }

            return total;
        }
    }
}
