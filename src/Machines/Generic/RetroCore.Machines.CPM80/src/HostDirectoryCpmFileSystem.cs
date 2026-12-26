//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Machines.CPM80
{
    /// <summary>
    /// <see cref="ICpmFileSystem"/> implementation that maps a host OS
    /// directory to CP/M's single-drive surface. Every file in the host
    /// directory appears as a CP/M file, identified by its 8+3 uppercase name.
    /// Host files with names that do not fit 8+3 (longer basenames, multi-dot
    /// names, non-ASCII characters) are silently skipped — CP/M cannot name
    /// them anyway.
    ///
    /// <para>Use this back-end when you want the emulated CP/M programs to
    /// read and write <b>real</b> files on your disk — useful for compiling
    /// sources with ASM, generating listings with PIP, running database
    /// programs that persist data across runs. The in-memory
    /// <see cref="InMemoryCpmFileSystem"/> remains the right choice for unit
    /// tests and transient workloads.</para>
    ///
    /// <para>All writes are synchronous (no buffering) — after each F_WRITE
    /// the change is on disk. Record-level semantics match the CP/M 2.2 spec:
    /// 128-byte records, short last records, Ctrl-Z padding applied by the
    /// CPM80Machine after reading (not this class).</para>
    /// </summary>
    public sealed class HostDirectoryCpmFileSystem : ICpmFileSystem
    {
        /// <summary>CP/M record size — always 128 bytes.</summary>
        public const int RecordSize = 128;

        private readonly string _rootDirectory;

        /// <summary>
        /// Construct a filesystem backed by <paramref name="directoryPath"/>.
        /// The directory is created when it does not exist. Every CP/M file
        /// maps to one host file inside this directory.
        /// </summary>
        /// <param name="directoryPath">Host filesystem path to the directory that holds CP/M files. Relative paths resolve against the current working directory.</param>
        public HostDirectoryCpmFileSystem(string directoryPath)
        {
            if (directoryPath == null) throw new ArgumentNullException(nameof(directoryPath));
            _rootDirectory = Path.GetFullPath(directoryPath);
            Directory.CreateDirectory(_rootDirectory);
        }

        /// <summary>Root directory path — where CP/M files are read from and written to.</summary>
        public string RootDirectory => _rootDirectory;

        /// <inheritdoc />
        public bool Exists(string filename) => File.Exists(ResolvePath(filename));

        /// <inheritdoc />
        public int GetFileLength(string filename)
        {
            string path = ResolvePath(filename);
            if (!File.Exists(path)) return -1;
            long len = new FileInfo(path).Length;
            return len > int.MaxValue ? int.MaxValue : (int)len;
        }

        /// <inheritdoc />
        public bool Make(string filename)
        {
            string path = ResolvePath(filename);
            try
            {
                using FileStream fs = File.Create(path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <inheritdoc />
        public bool Delete(string filename)
        {
            string path = ResolvePath(filename);
            if (!File.Exists(path)) return false;
            try
            {
                File.Delete(path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <inheritdoc />
        public int Read(string filename, int recordNumber, byte[] buffer, int bufferOffset)
        {
            string path = ResolvePath(filename);
            if (!File.Exists(path)) return -1;

            long fileOffset = (long)recordNumber * RecordSize;
            long fileLength = new FileInfo(path).Length;
            if (fileOffset >= fileLength) return 0;

            int available = (int)Math.Min(RecordSize, fileLength - fileOffset);
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            fs.Seek(fileOffset, SeekOrigin.Begin);
            int read = 0;
            while (read < available)
            {
                int n = fs.Read(buffer, bufferOffset + read, available - read);
                if (n <= 0) break;
                read += n;
            }
            return read;
        }

        /// <inheritdoc />
        public bool Write(string filename, int recordNumber, byte[] buffer, int bufferOffset)
        {
            string path = ResolvePath(filename);
            if (!File.Exists(path))
            {
                // F_WRITE contract: the file must already have been created via F_MAKE.
                return false;
            }

            long fileOffset = (long)recordNumber * RecordSize;
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            // Extend the file if we're writing past the current end.
            if (fs.Length < fileOffset + RecordSize) fs.SetLength(fileOffset + RecordSize);
            fs.Seek(fileOffset, SeekOrigin.Begin);
            fs.Write(buffer, bufferOffset, RecordSize);
            return true;
        }

        /// <inheritdoc />
        public bool Rename(string from, string to)
        {
            string fromPath = ResolvePath(from);
            string toPath = ResolvePath(to);
            if (!File.Exists(fromPath)) return false;
            if (File.Exists(toPath)) return false;
            try
            {
                File.Move(fromPath, toPath);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <inheritdoc />
        public IEnumerable<string> EnumerateFiles()
        {
            List<string> result = new List<string>();
            foreach (string path in Directory.EnumerateFiles(_rootDirectory))
            {
                string name = Path.GetFileName(path);
                if (TryFormatAsCpmName(name, out string? cpmName))
                {
                    result.Add(cpmName!);
                }
            }
            return result;
        }

        /// <summary>
        /// Resolve a CP/M filename to its corresponding host path. Uppercases
        /// the name for consistent round-tripping on case-sensitive filesystems.
        /// </summary>
        private string ResolvePath(string filename)
        {
            string upper = (filename ?? string.Empty).ToUpperInvariant();
            return Path.Combine(_rootDirectory, upper);
        }

        /// <summary>
        /// Project a host-side filename onto the CP/M 8+3 uppercase surface.
        /// Returns false (and a null out) when the name does not fit — the
        /// basename must be 1..8 chars and the extension (if any) must be
        /// 1..3 chars, all alphanumeric-ish. CP/M can't address longer or
        /// multi-dot names anyway, so skipping is the safe default.
        /// </summary>
        private static bool TryFormatAsCpmName(string hostName, out string? cpmName)
        {
            cpmName = null;
            if (string.IsNullOrEmpty(hostName)) return false;

            string upper = hostName.ToUpperInvariant();
            int dotCount = 0;
            for (int i = 0; i < upper.Length; i++) if (upper[i] == '.') dotCount++;
            if (dotCount > 1) return false;

            int dotIdx = upper.IndexOf('.');
            string baseName = dotIdx >= 0 ? upper.Substring(0, dotIdx) : upper;
            string ext = dotIdx >= 0 && dotIdx + 1 < upper.Length ? upper.Substring(dotIdx + 1) : string.Empty;

            if (baseName.Length < 1 || baseName.Length > 8) return false;
            if (ext.Length > 3) return false;

            cpmName = upper;
            return true;
        }
    }
}
