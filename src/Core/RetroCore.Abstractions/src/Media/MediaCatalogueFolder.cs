//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Media
{
    /// <summary>
    /// One folder of a directory-style archive as the user browses it: the folders below it and
    /// the files in it.
    /// </summary>
    public sealed class MediaCatalogueFolder
    {
        /// <summary>
        /// Creates a folder listing.
        /// </summary>
        /// <param name="path">The site-relative path of this folder.</param>
        /// <param name="folders">The folders directly below it, as release entries so they can be opened or resolved.</param>
        /// <param name="files">The files directly in it.</param>
        public MediaCatalogueFolder(string path, MediaCatalogueItem[] folders, MediaCatalogueFile[] files)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Folders = folders ?? Array.Empty<MediaCatalogueItem>();
            Files = files ?? Array.Empty<MediaCatalogueFile>();
        }

        /// <summary>
        /// The site-relative path of this folder.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// The folders directly below this one.
        /// </summary>
        public MediaCatalogueItem[] Folders { get; }

        /// <summary>
        /// The files directly in this folder.
        /// </summary>
        public MediaCatalogueFile[] Files { get; }
    }
}
