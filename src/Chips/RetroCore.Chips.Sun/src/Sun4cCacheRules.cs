//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// What a store does to a line of the Sun-4c cache: the boards have two different cache chips.
    /// </summary>
    public enum Sun4cCacheRules
    {
        /// <summary>
        /// The SPARCstation 1's S4-Cache: a store double never hits (S4 Chip Set, S4-Cache "Cache
        /// Hits"), and every store that misses drops the line (Programmer's Model 7.4).
        /// </summary>
        SparcStation1,

        /// <summary>
        /// The cache chip of the SPARCstation 2 and IPX: a store double can hit, and a store to a
        /// page that is not cacheable leaves the line alone when it misses.
        /// </summary>
        /// <remarks>
        /// No document of this chip was found. Both rules are what the self-tests of its two PROMs
        /// demand: "Cache Doubleword-Alignment Write Hit Test" (ss2-29.rom 0xFFE8DB3C) and "Cache
        /// Write Hit/Miss (Non-Cacheable) Test" (0xFFE8E3A4, which wants the tag still valid and
        /// the data unchanged).
        /// </remarks>
        SparcStation2,
    }
}
