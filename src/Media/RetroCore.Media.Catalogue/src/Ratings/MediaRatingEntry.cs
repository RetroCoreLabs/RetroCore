//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// One title in a ratings index: its name and other names, year, rating and genres, as one
    /// ratings database gives them.
    /// </summary>
    public sealed class MediaRatingEntry
    {
        /// <summary>
        /// Creates an entry.
        /// </summary>
        /// <param name="title">
        /// The title as the database writes it.
        /// </param>
        /// <param name="alternates">
        /// The database's other names for it (regional titles, spellings); may be empty.
        /// </param>
        /// <param name="year">
        /// The year of release, or 0 when the database does not say.
        /// </param>
        /// <param name="rating">
        /// The rating, or null when nobody has rated it there.
        /// </param>
        /// <param name="genres">
        /// The genres; may be empty.
        /// </param>
        /// <param name="sourceId">
        /// The title's id in the database.
        /// </param>
        public MediaRatingEntry(string title, string[] alternates, int year, MediaRating? rating, string[] genres, string sourceId)
        {
            Title = title ?? throw new ArgumentNullException(nameof(title));
            Alternates = alternates ?? Array.Empty<string>();
            Year = year;
            Rating = rating;
            Genres = genres ?? Array.Empty<string>();
            SourceId = sourceId ?? string.Empty;
        }

        /// <summary>
        /// The title as the database writes it.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// The database's other names for it.
        /// </summary>
        public string[] Alternates { get; }

        /// <summary>
        /// The year of release, or 0.
        /// </summary>
        public int Year { get; }

        /// <summary>
        /// The rating, or null when unrated.
        /// </summary>
        public MediaRating? Rating { get; }

        /// <summary>
        /// The genres.
        /// </summary>
        public string[] Genres { get; }

        /// <summary>
        /// The title's id in the database.
        /// </summary>
        public string SourceId { get; }
    }
}
