//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Machines.CPM80
{
    /// <summary>
    /// Storage back-end for the CP/M 2.2 file-I/O BDOS functions. Implementations
    /// can be in-memory (for tests), host-directory-backed (real files on disk),
    /// or archive-backed (disk images, zip files, network mounts).
    ///
    /// <para>File I/O in CP/M is organised around <b>records</b> of exactly 128
    /// bytes each. A file of length <c>N</c> bytes has <c>ceil(N / 128)</c>
    /// records; the last record may be short, in which case the file system
    /// returns the real bytes and CP/M pads the remainder with <c>0x1A</c>
    /// (Ctrl-Z, the CP/M end-of-text marker) — callers handle that.</para>
    ///
    /// <para>Filenames are passed in the standard <c>NAME.EXT</c> form, upper
    /// case, trimmed of padding spaces. Implementations should compare
    /// case-insensitively and store upper case.</para>
    ///
    /// <para>Every method returns a plain bool or int; no exceptions for
    /// "file not found" — a return of <c>false</c> / <c>-1</c> on the read
    /// side is the CP/M convention for EOF / missing, matching what the BDOS
    /// reports to the user program in register A.</para>
    /// </summary>
    public interface ICpmFileSystem
    {
        /// <summary>
        /// Probe for a file without opening it. Returns true if it exists in
        /// the backing store under the given name (case-insensitive).
        /// </summary>
        bool Exists(string filename);

        /// <summary>
        /// Return the length of <paramref name="filename"/> in bytes, or <c>-1</c>
        /// if the file does not exist. Used by the FCB open to populate the
        /// record-count field so tests can reason about EOF without round-tripping.
        /// </summary>
        int GetFileLength(string filename);

        /// <summary>
        /// Create an empty file (or truncate an existing file to 0 bytes) and
        /// mark it as available for subsequent <see cref="Write"/> calls.
        /// Returns false only on unrecoverable storage errors — the CP/M
        /// F_MAKE function only returns failure when the directory is full,
        /// which in-memory / host-directory backends don't simulate.
        /// </summary>
        bool Make(string filename);

        /// <summary>
        /// Delete <paramref name="filename"/> from the backing store. Returns
        /// true if a file was removed; false if nothing matched.
        /// </summary>
        bool Delete(string filename);

        /// <summary>
        /// Read one 128-byte record from <paramref name="filename"/> at
        /// zero-based <paramref name="recordNumber"/>. Copies up to 128 bytes
        /// into <paramref name="buffer"/> starting at
        /// <paramref name="bufferOffset"/>.
        /// </summary>
        /// <returns>
        /// Bytes actually copied: 128 for a full record, 1..127 for the last
        /// record of a file whose length isn't record-aligned, 0 for EOF past
        /// the end of file, -1 for "file does not exist".
        /// </returns>
        int Read(string filename, int recordNumber, byte[] buffer, int bufferOffset);

        /// <summary>
        /// Write exactly 128 bytes from <paramref name="buffer"/> starting at
        /// <paramref name="bufferOffset"/> into <paramref name="filename"/> at
        /// zero-based <paramref name="recordNumber"/>. Extends the file to
        /// accommodate the record when writing past the current end.
        /// </summary>
        /// <returns>True on success, false if the file was not created via <see cref="Make"/> (F_MAKE must come before F_WRITE).</returns>
        bool Write(string filename, int recordNumber, byte[] buffer, int bufferOffset);

        /// <summary>
        /// Rename <paramref name="from"/> to <paramref name="to"/>. Returns true
        /// when the source existed and the rename succeeded, false if the
        /// source is missing or the target already exists.
        /// </summary>
        bool Rename(string from, string to);

        /// <summary>
        /// Enumerate every file in the filesystem by its CP/M 8+3 uppercase
        /// name. Used by <c>F_SFIRST</c> / <c>F_SNEXT</c> to match against a
        /// wildcard FCB pattern. Backends that store files under longer /
        /// lower-case names should project them onto the CP/M naming
        /// convention (or skip files that don't fit 8+3).
        /// </summary>
        IEnumerable<string> EnumerateFiles();
    }
}
