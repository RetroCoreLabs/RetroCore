//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One value of one filter group, with how many releases have it.
    /// </summary>
    public sealed class MediaReleaseFacet
    {
        /// <summary>
        /// Creates a counted value.
        /// </summary>
        /// <param name="value">
        /// The value the filter is ticked with.
        /// </param>
        /// <param name="label">
        /// The words a host shows.
        /// </param>
        /// <param name="count">
        /// How many releases have it.
        /// </param>
        public MediaReleaseFacet(string value, string label, int count)
        {
            Value = value ?? string.Empty;
            Label = label ?? string.Empty;
            Count = count;
        }

        /// <summary>
        /// The value the filter is ticked with.
        /// </summary>
        public string Value { get; }

        /// <summary>
        /// The words a host shows.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// How many releases have it.
        /// </summary>
        public int Count { get; }
    }
}
