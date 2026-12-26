//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Desktop
{
    /// <summary>
    /// The filters of the machine gallery (CPU, brand, search text, Favourites, Recent), kept
    /// while the program runs so the gallery opens again the way it was left.
    /// </summary>
    /// <remarks>
    /// Kept in memory only, never in a file: they do not survive the program closing (Ronny,
    /// 2026-11-18). One holder belongs to the main window and is handed to every gallery it
    /// opens; a new holder (a new program run) starts with every filter empty. Not a static, so
    /// tests and windows never share one by accident.
    /// </remarks>
    public sealed class GalleryFilters
    {
        /// <summary>
        /// Gets or sets the CPU family picked, or null for all.
        /// </summary>
        public string? Cpu { get; set; }

        /// <summary>
        /// Gets or sets the brand picked, or null for all.
        /// </summary>
        public string? Brand { get; set; }

        /// <summary>
        /// Gets or sets the search text (empty for none).
        /// </summary>
        public string Search { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether only starred machines are shown.
        /// </summary>
        public bool FavouritesOnly { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether only recently started machines are shown.
        /// </summary>
        public bool RecentOnly { get; set; }

        /// <summary>
        /// Sets every filter back to empty.
        /// </summary>
        public void Clear()
        {
            Cpu = null;
            Brand = null;
            Search = string.Empty;
            FavouritesOnly = false;
            RecentOnly = false;
        }
    }
}
