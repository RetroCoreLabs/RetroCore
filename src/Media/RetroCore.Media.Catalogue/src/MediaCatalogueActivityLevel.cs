//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// How much a line in the catalogue's activity log matters.
    /// </summary>
    public enum MediaCatalogueActivityLevel
    {
        /// <summary>
        /// A step of background work: a page listed, an index read, a file typed.
        /// </summary>
        Progress,

        /// <summary>
        /// The start or the end of a piece of work, with what it found.
        /// </summary>
        Info,

        /// <summary>
        /// Something that worked only in part: a site that gave fewer results than asked, a stale index kept.
        /// </summary>
        Warning,

        /// <summary>
        /// A site or a step that failed; the work went on with the other sites.
        /// </summary>
        Error,
    }
}
