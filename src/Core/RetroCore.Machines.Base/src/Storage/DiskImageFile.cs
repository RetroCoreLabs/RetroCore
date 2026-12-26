//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// Opens a disk image for a mount with the one-writer rule: a writable mount is the image's only writer,
    /// in this program and in any other, while read-only mounts may open it beside the writer.
    /// </summary>
    /// <remarks>
    /// <para><b>Why</b></para>
    /// Ronny's decision 2026-12-10, after two Sun-3 runs wrote one disk at the same time: two machines writing
    /// one file system damage it. Every mount that opens an image file goes through <see cref="Open"/>
    /// (<see cref="FileSystemStorageBackend"/> and the slot registry's stream-only slots), so no slot can
    /// skip the rule.
    /// <para><b>How, per system</b></para>
    /// Mechanisms:
    ///  - Windows: the share mode. A writable mount lets others only read (FileShare.Read); a read-only mount
    ///    lets anyone open the image (FileShare.ReadWrite). Windows refuses a second writer itself.
    ///  - Linux: the share mode is not enforced between programs (measured in WSL, .NET 10: a second writer
    ///    opened the image). A writable mount also takes the system's record lock over the whole file
    ///    (FileStream.Lock), which refuses another program's writable mount, such as another Docker container
    ///    on the same mounted folder. That lock belongs to the whole program, so a list of this program's own
    ///    writable mounts refuses a second one here.
    ///  - NOT PROTECTED: native macOS, where .NET does not offer FileStream.Lock. Docker on a Mac runs Linux,
    ///    so containers are covered.
    /// The lock is advisory: a program that does not lock (a hex editor) is not stopped. A mount that was
    /// closed, or collected without being closed, no longer counts.
    /// <para><b>History</b></para>
    /// Before 2026-12-10 a writable mount was also FileShare.ReadWrite, to allow a fresh mount while an
    /// earlier handle of the same image was still open waiting for the garbage collector (commit 4c00d716d).
    /// Now a writer handle must be closed before the image is mounted writable again. The read-only share
    /// lets tape_file.LoadFile read alongside a StorageManager mount.
    /// </remarks>
    public static class DiskImageFile
    {
        // This program's writable mounts on Linux, by full path.
        private static readonly Dictionary<string, WeakReference<FileStream>> s_writers = new Dictionary<string, WeakReference<FileStream>>(StringComparer.Ordinal);
        private static readonly object s_writersLock = new object();

        /// <summary>
        /// Opens an existing image for a mount.
        /// </summary>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <param name="readOnly">
        /// True for a read-only mount, false for the image's one writer.
        /// </param>
        /// <returns>
        /// The open stream; the caller owns it.
        /// </returns>
        /// <exception cref="DiskImageInUseException">
        /// Thrown when another writer has the image, or another program holds it in a way that blocks reading;
        /// the message says so in plain words.
        /// </exception>
        public static FileStream Open(string path, bool readOnly)
        {
            FileAccess access = readOnly ? FileAccess.Read : FileAccess.ReadWrite;
            FileShare share = readOnly ? FileShare.ReadWrite : FileShare.Read;
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, access, share);
            }
            catch (IOException ex) when (IsSharingViolation(ex))
            {
                throw new DiskImageInUseException(readOnly
                    ? path + " cannot be opened: another program has it open in a way that blocks reading."
                    : SecondWriterMessage(path), ex);
            }

            if (!readOnly && OperatingSystem.IsLinux())
            {
                LockForOneWriter(stream, path);
            }
            return stream;
        }

        /// <summary>
        /// The plain words for an image that already has a writer.
        /// </summary>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <returns>
        /// The message.
        /// </returns>
        public static string SecondWriterMessage(string path)
        {
            return path + " is already open for writing (by another emulator or program, or by an earlier mount here that was not closed). Two writers would damage the disk image; close the other one first, or mount it read-only.";
        }

        // True for a sharing or lock violation: on Windows ERROR_SHARING_VIOLATION (32) and
        // ERROR_LOCK_VIOLATION (33), carried in the low 16 bits of the HResult.
        private static bool IsSharingViolation(IOException ex)
        {
            int code = ex.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        // Linux: this program's list first (the record lock would let a second mount here through), then the
        // record lock over the whole file for every other program. The stream is closed when refused.
        [System.Runtime.Versioning.SupportedOSPlatform("linux")]
        private static void LockForOneWriter(FileStream stream, string path)
        {
            string key = Path.GetFullPath(path);
            lock (s_writersLock)
            {
                if (s_writers.TryGetValue(key, out WeakReference<FileStream>? earlier)
                    && earlier.TryGetTarget(out FileStream? earlierStream)
                    && !earlierStream.SafeFileHandle.IsClosed)
                {
                    stream.Dispose();
                    throw new DiskImageInUseException(SecondWriterMessage(path), null);
                }
                try
                {
                    stream.Lock(0, long.MaxValue);
                }
                catch (IOException ex)
                {
                    stream.Dispose();
                    throw new DiskImageInUseException(SecondWriterMessage(path), ex);
                }
                s_writers[key] = new WeakReference<FileStream>(stream);
            }
        }
    }

    /// <summary>
    /// A disk image that cannot be mounted because another writer has it; the message says so in plain words.
    /// </summary>
    public sealed class DiskImageInUseException : IOException
    {
        /// <summary>
        /// Creates the exception.
        /// </summary>
        /// <param name="message">
        /// The plain-words reason.
        /// </param>
        /// <param name="inner">
        /// The system's own error, or null.
        /// </param>
        public DiskImageInUseException(string message, Exception? inner)
            : base(message, inner)
        {
        }
    }
}
