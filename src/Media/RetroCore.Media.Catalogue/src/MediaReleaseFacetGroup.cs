//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The filter groups a host lists beside the releases.
    /// </summary>
    public enum MediaReleaseFacetGroup
    {
        /// <summary>
        /// Disk, tape, cartridge, program and the uncertain kinds.
        /// </summary>
        Kind,

        /// <summary>
        /// What the site files a release under: games, demos, applications.
        /// </summary>
        Category,

        /// <summary>
        /// The publisher, group or producer.
        /// </summary>
        Publisher,

        /// <summary>
        /// The decade of release.
        /// </summary>
        Decade,

        /// <summary>
        /// The CPU a release was made for, where the site says (the Mac library does; 68000 or 68020).
        /// </summary>
        Cpu,

        /// <summary>
        /// The rating in whole stars, 5 down to 0, and the releases no ratings database has scored.
        /// </summary>
        Rating,

        /// <summary>
        /// The genres a ratings database files a release under; a release can be in several.
        /// </summary>
        Genre,
    }
}
