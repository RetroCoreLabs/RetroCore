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
    /// What a site provider can do, so a host shows only the controls that work for it.
    /// </summary>
    [Flags]
    public enum MediaCatalogueCapabilities
    {
        /// <summary>
        /// Nothing beyond listing its name.
        /// </summary>
        None = 0,

        /// <summary>
        /// The site is a folder tree the user can walk with <see cref="IMediaCatalogueProvider.Browse"/>.
        /// </summary>
        Browse = 1 << 0,

        /// <summary>
        /// The site answers <see cref="IMediaCatalogueProvider.Search"/> with releases matching words.
        /// </summary>
        Search = 1 << 1,

        /// <summary>
        /// Releases carry cover scans or screenshots.
        /// </summary>
        Pictures = 1 << 2,

        /// <summary>
        /// Files carry an MD5 the download can be checked against.
        /// </summary>
        Checksums = 1 << 3,

        /// <summary>
        /// The site is walked into a cached index, so <see cref="IMediaCatalogueProvider.CheckForUpdates"/>
        /// and <see cref="IMediaCatalogueProvider.UntypedItems"/> do work, and a host can offer a
        /// "Check for updates" button.
        /// </summary>
        Indexed = 1 << 4,
    }
}
