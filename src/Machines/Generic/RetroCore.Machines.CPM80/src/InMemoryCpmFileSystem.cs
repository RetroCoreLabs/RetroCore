//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.CPM80
{
    /// <summary>
    /// Simple in-memory implementation of <see cref="ICpmFileSystem"/>. Every
    /// file lives as a <c>byte[]</c> in a case-insensitive dictionary; no disk
    /// I/O is performed. Used by the CPM80 test harness (tests drop files in
    /// via <see cref="SeedFile"/>) and by small demos that need a transient
    /// filesystem. Default implementation used by <see cref="CPM80Machine"/>
    /// when no other filesystem is wired in.
    ///
    /// <para>Semantics match the CP/M 2.2 BDOS contract: records are 128 bytes,
    /// reads past EOF return 0, writes extend the file, F_MAKE creates a file
    /// visible to subsequent reads.</para>
    /// </summary>
    public sealed class InMemoryCpmFileSystem : ICpmFileSystem
    {
        /// <summary>CP/M record size — always 128 bytes.</summary>
        public const int RecordSize = 128;

        private readonly Dictionary<string, byte[]> _files =
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Seed a file directly — test harness convenience. The data is copied, so later mutations on <paramref name="data"/> don't affect the filesystem.</summary>
        public void SeedFile(string filename, byte[] data)
        {
            if (filename == null) throw new ArgumentNullException(nameof(filename));
            if (data == null) throw new ArgumentNullException(nameof(data));
            byte[] copy = new byte[data.Length];
            Array.Copy(data, copy, data.Length);
            _files[filename.ToUpperInvariant()] = copy;
        }

        /// <summary>Snapshot the contents of <paramref name="filename"/>. Returns a copy; mutation doesn't affect the filesystem.</summary>
        public byte[] GetFileContents(string filename)
        {
            if (!_files.TryGetValue(filename.ToUpperInvariant(), out byte[]? data)) return Array.Empty<byte>();
            byte[] copy = new byte[data.Length];
            Array.Copy(data, copy, data.Length);
            return copy;
        }

        /// <summary>Number of files currently in the filesystem.</summary>
        public int Count => _files.Count;

        /// <inheritdoc />
        public bool Exists(string filename) => _files.ContainsKey(filename.ToUpperInvariant());

        /// <inheritdoc />
        public int GetFileLength(string filename)
        {
            return _files.TryGetValue(filename.ToUpperInvariant(), out byte[]? data) ? data.Length : -1;
        }

        /// <inheritdoc />
        public bool Make(string filename)
        {
            _files[filename.ToUpperInvariant()] = Array.Empty<byte>();
            return true;
        }

        /// <inheritdoc />
        public bool Delete(string filename) => _files.Remove(filename.ToUpperInvariant());

        /// <inheritdoc />
        public int Read(string filename, int recordNumber, byte[] buffer, int bufferOffset)
        {
            if (!_files.TryGetValue(filename.ToUpperInvariant(), out byte[]? data)) return -1;
            int fileOffset = recordNumber * RecordSize;
            if (fileOffset >= data.Length) return 0;   // past EOF
            int available = Math.Min(RecordSize, data.Length - fileOffset);
            Array.Copy(data, fileOffset, buffer, bufferOffset, available);
            return available;
        }

        /// <inheritdoc />
        public bool Write(string filename, int recordNumber, byte[] buffer, int bufferOffset)
        {
            string key = filename.ToUpperInvariant();
            if (!_files.TryGetValue(key, out byte[]? data))
            {
                return false;   // F_MAKE must come before F_WRITE — CP/M error contract
            }

            int required = (recordNumber + 1) * RecordSize;
            if (data.Length < required)
            {
                byte[] grown = new byte[required];
                Array.Copy(data, grown, data.Length);
                data = grown;
                _files[key] = data;
            }
            Array.Copy(buffer, bufferOffset, data, recordNumber * RecordSize, RecordSize);
            return true;
        }

        /// <inheritdoc />
        public IEnumerable<string> EnumerateFiles()
        {
            // Return a snapshot of the keys — callers may mutate the filesystem
            // while iterating (e.g., F_SNEXT following a F_DELETE in between).
            List<string> snapshot = new List<string>(_files.Count);
            foreach (string key in _files.Keys) snapshot.Add(key);
            return snapshot;
        }

        /// <inheritdoc />
        public bool Rename(string from, string to)
        {
            string fromKey = from.ToUpperInvariant();
            string toKey = to.ToUpperInvariant();
            if (!_files.TryGetValue(fromKey, out byte[]? data)) return false;
            if (_files.ContainsKey(toKey)) return false;
            _files.Remove(fromKey);
            _files[toKey] = data;
            return true;
        }
    }
}
