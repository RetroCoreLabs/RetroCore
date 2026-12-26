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
    /// A release with its files listed: the media files that can be downloaded and mounted, and
    /// the pictures that go with them.
    /// </summary>
    public sealed class MediaCatalogueRelease
    {
        /// <summary>
        /// Creates a resolved release.
        /// </summary>
        /// <param name="item">The release the files belong to.</param>
        /// <param name="files">The non-picture files: images, zips, documents.</param>
        /// <param name="pictures">The cover scans, inlays and screenshots.</param>
        public MediaCatalogueRelease(MediaCatalogueItem item, MediaCatalogueFile[] files, MediaCatalogueFile[] pictures)
        {
            Item = item ?? throw new ArgumentNullException(nameof(item));
            Files = files ?? Array.Empty<MediaCatalogueFile>();
            Pictures = pictures ?? Array.Empty<MediaCatalogueFile>();
        }

        /// <summary>
        /// The release the files belong to.
        /// </summary>
        public MediaCatalogueItem Item { get; }

        /// <summary>
        /// The non-picture files: tape and disk images, zips, documents.
        /// </summary>
        public MediaCatalogueFile[] Files { get; }

        /// <summary>
        /// The cover scans, inlays and screenshots.
        /// </summary>
        public MediaCatalogueFile[] Pictures { get; }
    }
}
