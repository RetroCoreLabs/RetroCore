//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Where a local file in the picker's list was found.
    /// </summary>
    public enum LocalMediaPlace
    {
        /// <summary>
        /// Mounted before, from the machine's recent-media list.
        /// </summary>
        Recent,

        /// <summary>
        /// In the machine's own media folder for the category (for example <c>Media/Tapes</c>).
        /// </summary>
        MediaFolder,

        /// <summary>
        /// Under the machine's <c>Downloads</c> folder, including unpacked zips.
        /// </summary>
        Downloads,
    }

    /// <summary>
    /// One file on this computer that a pick request's target can take.
    /// </summary>
    public sealed class LocalMediaFile
    {
        /// <summary>
        /// Creates the entry.
        /// </summary>
        /// <param name="path">
        /// The absolute path.
        /// </param>
        /// <param name="place">
        /// Where it was found.
        /// </param>
        /// <param name="sizeBytes">
        /// The size in bytes.
        /// </param>
        /// <param name="modifiedUtc">
        /// When it was last written.
        /// </param>
        public LocalMediaFile(string path, LocalMediaPlace place, long sizeBytes, DateTime modifiedUtc)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Place = place;
            SizeBytes = sizeBytes;
            ModifiedUtc = modifiedUtc;
        }

        /// <summary>
        /// The absolute path.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Where it was found.
        /// </summary>
        public LocalMediaPlace Place { get; }

        /// <summary>
        /// The size in bytes.
        /// </summary>
        public long SizeBytes { get; }

        /// <summary>
        /// When it was last written, UTC.
        /// </summary>
        public DateTime ModifiedUtc { get; }

        /// <summary>
        /// The file name without its folder.
        /// </summary>
        public string FileName => System.IO.Path.GetFileName(Path);
    }
}
