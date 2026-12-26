//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// File system storage backend for native platforms (Windows, Linux, macOS).
    /// Uses synchronous FileStream I/O for disk image access.
    ///
    /// <para>
    /// <b>Platform Support:</b>
    /// - Windows: Full support (NTFS, FAT32, exFAT)
    /// - Linux: Full support (ext4, xfs, btrfs, etc.)
    /// - macOS: Full support (APFS, HFS+)
    /// - WebAssembly: NOT supported (use MemfsStorageBackend instead)
    /// </para>
    ///
    /// <para>
    /// <b>Thread Safety:</b> NOT thread-safe. Create separate backend instances per thread.
    /// </para>
    /// </summary>
    /// <remarks>
    /// <b>Usage Example:</b>
    /// <code>
    /// // Create backend
    /// var backend = new FileSystemStorageBackend();
    ///
    /// // Open disk image
    /// IStorageHandle handle = backend.Open(@"E:\disks\sintran.img", readOnly: true);
    ///
    /// // Read data
    /// byte[] block = handle.ReadBlock(0, 512);
    ///
    /// // Close
    /// backend.Close(handle);
    /// </code>
    /// </remarks>
    public class FileSystemStorageBackend : IStorageBackend
    {
        /// <summary>
        /// Open a file from the file system and return a handle (synchronous operation).
        /// </summary>
        /// <param name="resourcePath">Absolute path to file (e.g., @"E:\disks\sintran.img")</param>
        /// <param name="readOnly">If true, opens file in read-only mode</param>
        /// <returns>Handle to opened file</returns>
        /// <exception cref="FileNotFoundException">File not found</exception>
        /// <exception cref="IOException">I/O error opening file</exception>
        /// <exception cref="UnauthorizedAccessException">Permission denied</exception>
        public IStorageHandle Open(string resourcePath, bool readOnly)
        {
            try
            {
                // Directories (e.g., split-file tape images) don't need a FileStream.
                // Create a path-only handle so StorageManager tracks the mount and
                // DeviceInfoCallback can return the path for the tape device to load.
                if (Directory.Exists(resourcePath))
                {
                    FileSystemStorageHandle dirHandle = new FileSystemStorageHandle(resourcePath, null, true);
                    Logger.Log($"FileSystem: Mounted directory {Path.GetFileName(resourcePath)} (tape image)",
                        Logger.LogLevel.Device);
                    return dirHandle;
                }

                // CPTP tape files: the tape_file class manages its own FileStreams.
                // Don't open a FileStream here — just store the path. Otherwise the
                // StorageManager's FileStream lock prevents tape_file from opening it.
                if (IsCptpFile(resourcePath))
                {
                    long size = new FileInfo(resourcePath).Length;
                    FileSystemStorageHandle tapeHandle = new FileSystemStorageHandle(resourcePath, null, true);
                    Logger.Log($"FileSystem: Registered CPTP tape {Path.GetFileName(resourcePath)} ({size} bytes)",
                        Logger.LogLevel.Device);
                    return tapeHandle;
                }

                // A read-only mount lets others open the image too, so tape_file.LoadFile can read
                // alongside the StorageManager mount; a writable mount is the image's one writer.
                // The rule (Ronny's decision 2026-12-10) lives in DiskImageFile, which the slot
                // registry's own opens use too.
                FileStream fileStream = DiskImageFile.Open(resourcePath, readOnly);

                // A fixed VHD is the disk bytes followed by a 512-byte trailer (FixedVhd). The handle then shows
                // only the disk bytes, so the guest sees the disk the trailer describes and can never write over
                // the trailer. A VHD that cannot be used (dynamic, differencing, damaged) is refused here instead
                // of being read as raw sectors, which would hand the machine garbage. A file with no trailer is a
                // raw image and is shown whole, as before.
                FileSystemStorageHandle handle;
                VhdProbeResult vhd = FixedVhd.Probe(fileStream, out FixedVhdFooter footer, out string? vhdProblem);
                if (vhd == VhdProbeResult.NotUsable)
                {
                    fileStream.Dispose();
                    throw new IOException($"{Path.GetFileName(resourcePath)}: {vhdProblem}");
                }
                if (vhd == VhdProbeResult.Fixed)
                {
                    handle = new FileSystemStorageHandle(resourcePath, fileStream, readOnly, footer.DiskBytes);
                    Logger.Log($"FileSystem: {Path.GetFileName(resourcePath)} is a fixed VHD: {footer.DiskBytes} disk bytes, "
                        + $"{footer.Cylinders}/{footer.Heads}/{footer.SectorsPerTrack} C/H/S in its trailer", Logger.LogLevel.Device);
                }
                else
                {
                    handle = new FileSystemStorageHandle(resourcePath, fileStream, readOnly);
                }

                Logger.Log($"FileSystem: Opened {Path.GetFileName(resourcePath)} ({handle.Size} bytes, {(readOnly ? "R/O" : "R/W")})",
                    Logger.LogLevel.Device);

                return handle;
            }
            catch (FileNotFoundException ex)
            {
                Logger.Log($"FileSystem: File not found: {resourcePath}", Logger.LogLevel.Error);
                throw new FileNotFoundException($"Storage file not found: {resourcePath}", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                Logger.Log($"FileSystem: Access denied: {resourcePath}", Logger.LogLevel.Error);
                throw new UnauthorizedAccessException($"Access denied to storage file: {resourcePath}", ex);
            }
            catch (DiskImageInUseException ex)
            {
                Logger.Log($"FileSystem: {ex.Message}", Logger.LogLevel.Error);
                throw;
            }
            catch (IOException ex)
            {
                Logger.Log($"FileSystem: I/O error opening {resourcePath}: {ex.Message}", Logger.LogLevel.Error);
                throw new IOException($"I/O error opening storage file: {resourcePath}", ex);
            }
        }

        /// <summary>
        /// Check if file exists on file system (synchronous operation).
        /// </summary>
        /// <param name="resourcePath">Absolute path to file</param>
        /// <returns>True if file exists, false otherwise</returns>
        public bool Exists(string resourcePath)
        {
            return File.Exists(resourcePath);
        }

        /// <summary>
        /// Get file size in bytes (synchronous operation).
        /// </summary>
        /// <param name="resourcePath">Absolute path to file</param>
        /// <returns>Size in bytes</returns>
        /// <exception cref="FileNotFoundException">File not found</exception>
        public long GetSize(string resourcePath)
        {
            if (!File.Exists(resourcePath))
                throw new FileNotFoundException($"File not found: {resourcePath}");

            FileInfo fileInfo = new FileInfo(resourcePath);
            return fileInfo.Length;
        }

        /// <summary>
        /// Check if a file is a CPTP tape image by reading the first 5 bytes.
        /// </summary>
        static bool IsCptpFile(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Span<byte> header = stackalloc byte[5];
                int read = fs.Read(header);
                return read >= 5 && header[0] == 'C' && header[1] == 'P' && header[2] == 'T' && header[3] == 'P' && header[4] == ':';
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Close and dispose file handle (synchronous operation).
        /// </summary>
        /// <param name="handle">Handle to close</param>
        public void Close(IStorageHandle handle)
        {
            if (handle is FileSystemStorageHandle fsHandle)
            {
                Logger.Log($"FileSystem: Closed {Path.GetFileName(fsHandle.ResourcePath)}", Logger.LogLevel.Device);
                fsHandle.Dispose();
            }
        }
    }
}
