//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// A source of files an <see cref="IECDiskDrive"/> can serve — a CBM disk
    /// image (<see cref="CbmDiskImage"/>), a CP/M disk, or a host folder
    /// (<see cref="FolderDiskImage"/>). The drive only needs the directory and the
    /// ability to read a named file; it does not care how they are stored.
    /// </summary>
    public interface IDiskImage
    {
        /// <summary>The 16-character disk / volume name shown in the directory header.</summary>
        string DiskName { get; }

        /// <summary>The two-character disk ID.</summary>
        string DiskId { get; }

        /// <summary>The two-character DOS type (e.g. <c>2A</c>).</summary>
        string DosType { get; }

        /// <summary>Free blocks reported on the "BLOCKS FREE" directory line.</summary>
        int BlocksFree { get; }

        /// <summary>Enumerate the directory entries in disk order.</summary>
        /// <returns>The directory entries.</returns>
        IReadOnlyList<CbmFileEntry> Directory();

        /// <summary>
        /// Looks a file up: the first one in the directory that <see cref="ReadFile"/> would
        /// read for the same name.
        /// </summary>
        /// <param name="pattern">File name or pattern.</param>
        /// <returns>The entry, or <c>null</c> when no file matches.</returns>
        CbmFileEntry? FindFile(string pattern);

        /// <summary>
        /// Read a file's raw bytes by name. CBM wildcards (<c>*</c> / <c>?</c>) are
        /// honoured by the matching rules of the implementation.
        /// </summary>
        /// <param name="name">File name (or pattern).</param>
        /// <returns>The file bytes, or null when no file matches.</returns>
        byte[]? ReadFile(string name);
    }
}
