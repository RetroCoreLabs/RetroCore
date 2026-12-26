//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// One file or folder in a folder listing of a disk image.
    /// </summary>
    public readonly struct DiskImageEntry
    {
        /// <summary>
        /// Creates a listing entry.
        /// </summary>
        /// <param name="name">
        /// The name, such as <c>CONFIG.SYS</c>.
        /// </param>
        /// <param name="isFolder">
        /// Whether the entry is a folder.
        /// </param>
        /// <param name="size">
        /// The size in bytes; 0 for a folder.
        /// </param>
        /// <param name="written">
        /// The last-written time, or <c>null</c> when the entry holds none.
        /// </param>
        public DiskImageEntry(string name, bool isFolder, long size, DateTime? written)
        {
            Name = name;
            IsFolder = isFolder;
            Size = size;
            Written = written;
        }

        /// <summary>
        /// Gets the name, such as <c>CONFIG.SYS</c>.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets a value indicating whether the entry is a folder.
        /// </summary>
        public bool IsFolder { get; }

        /// <summary>
        /// Gets the size in bytes; 0 for a folder.
        /// </summary>
        public long Size { get; }

        /// <summary>
        /// Gets the last-written time, or <c>null</c> when the entry holds none.
        /// </summary>
        public DateTime? Written { get; }
    }
}
