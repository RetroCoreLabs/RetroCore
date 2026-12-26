//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The orders a host can list releases in.
    /// </summary>
    public enum MediaReleaseSort
    {
        /// <summary>
        /// The order the sites listed them in.
        /// </summary>
        AsListed,

        /// <summary>
        /// By title, A to Z.
        /// </summary>
        Title,

        /// <summary>
        /// By year, oldest first; releases with no year last.
        /// </summary>
        Year,

        /// <summary>
        /// By rating, best first, more votes first on a tie; unrated releases last.
        /// </summary>
        Rating,

        /// <summary>
        /// By category, then by rating inside each category, so "the best games" and "the best
        /// demos" read in one list.
        /// </summary>
        CategoryThenRating,

        /// <summary>
        /// By publisher, A to Z; releases with no publisher last.
        /// </summary>
        Publisher,
    }
}
