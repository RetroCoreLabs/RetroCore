//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// What one import of a downloaded archive did: where it was unpacked, the releases it lists,
    /// and what the archive's own table named that the zip does not hold.
    /// </summary>
    public sealed class MediaArchiveImportResult
    {
        /// <summary>
        /// Creates the result.
        /// </summary>
        /// <param name="root">
        /// The root a source names the unpacked archive by: its folder name under the archives folder.
        /// </param>
        /// <param name="folder">
        /// The folder the archive was unpacked into.
        /// </param>
        /// <param name="tableMember">
        /// The member of the zip the releases were read from, or empty when the zip has no table.
        /// </param>
        /// <param name="items">
        /// The releases, one per table row that names a file the zip holds, then one per other media file.
        /// </param>
        /// <param name="filesUnpacked">
        /// The number of files the zip holds.
        /// </param>
        /// <param name="rowsWithoutFile">
        /// The table rows that name no file at all (a game the archive lists but has no disk of).
        /// </param>
        /// <param name="missingFiles">
        /// The file names table rows give that the zip does not hold.
        /// </param>
        /// <param name="extraFiles">
        /// The media files no table row names, listed by their own names.
        /// </param>
        /// <param name="explanation">
        /// What was done, in plain words, for the user.
        /// </param>
        public MediaArchiveImportResult(string root, string folder, string tableMember, MediaCatalogueItem[] items, int filesUnpacked, int rowsWithoutFile, string[] missingFiles, int extraFiles, string explanation)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            Folder = folder ?? throw new ArgumentNullException(nameof(folder));
            TableMember = tableMember ?? string.Empty;
            Items = items ?? Array.Empty<MediaCatalogueItem>();
            FilesUnpacked = filesUnpacked;
            RowsWithoutFile = rowsWithoutFile;
            MissingFiles = missingFiles ?? Array.Empty<string>();
            ExtraFiles = extraFiles;
            Explanation = explanation ?? string.Empty;
        }

        /// <summary>
        /// The root a source names the unpacked archive by: its folder name under the archives folder.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// The folder the archive was unpacked into.
        /// </summary>
        public string Folder { get; }

        /// <summary>
        /// The member of the zip the releases were read from, or empty when the zip has no table.
        /// </summary>
        public string TableMember { get; }

        /// <summary>
        /// The releases the archive lists.
        /// </summary>
        public MediaCatalogueItem[] Items { get; }

        /// <summary>
        /// The number of files the zip holds, all unpacked.
        /// </summary>
        public int FilesUnpacked { get; }

        /// <summary>
        /// The table rows that name no file at all.
        /// </summary>
        public int RowsWithoutFile { get; }

        /// <summary>
        /// The file names table rows give that the zip does not hold.
        /// </summary>
        public string[] MissingFiles { get; }

        /// <summary>
        /// The media files no table row names, listed by their own names.
        /// </summary>
        public int ExtraFiles { get; }

        /// <summary>
        /// What was done, in plain words, for the user.
        /// </summary>
        public string Explanation { get; }
    }
}
