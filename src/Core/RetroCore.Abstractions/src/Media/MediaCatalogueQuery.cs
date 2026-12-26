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
    /// What the user is looking for: words that must appear in the title or publisher, and an
    /// upper bound on how many releases to return.
    /// </summary>
    public sealed class MediaCatalogueQuery
    {
        /// <summary>
        /// Creates a query.
        /// </summary>
        /// <param name="text">
        /// The search words. Empty means "everything under the root", bounded by <paramref name="maxResults"/>.
        /// </param>
        /// <param name="maxResults">The most releases to return; 0 means no bound.</param>
        public MediaCatalogueQuery(string text, int maxResults)
        {
            Text = text ?? string.Empty;
            MaxResults = maxResults;
            Words = SplitWords(Text);
        }

        /// <summary>
        /// The search text as typed.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// The search text split into lowercase words; every word must match.
        /// </summary>
        public string[] Words { get; }

        /// <summary>
        /// The most releases to return; 0 means no bound.
        /// </summary>
        public int MaxResults { get; }

        /// <summary>
        /// True when every word of the query appears in the text, ignoring case.
        /// </summary>
        /// <param name="candidate">The title plus publisher of a release.</param>
        /// <returns>True when it matches.</returns>
        public bool Matches(string candidate)
        {
            for (int i = 0; i < Words.Length; i++)
            {
                if (candidate.IndexOf(Words[i], StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static string[] SplitWords(string text)
        {
            string[] parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = parts[i].ToLowerInvariant();
            }
            return parts;
        }
    }
}
