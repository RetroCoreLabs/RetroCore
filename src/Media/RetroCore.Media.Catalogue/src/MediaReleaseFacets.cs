//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Every filter group's counted values for one list of releases.
    /// </summary>
    public sealed class MediaReleaseFacets
    {
        /// <summary>
        /// Creates the counts.
        /// </summary>
        /// <param name="kinds">
        /// The kinds, in the fixed display order.
        /// </param>
        /// <param name="categories">
        /// The categories, most releases first.
        /// </param>
        /// <param name="publishers">
        /// The publishers, most releases first.
        /// </param>
        /// <param name="decades">
        /// The decades, oldest first.
        /// </param>
        public MediaReleaseFacets(MediaReleaseFacet[] kinds, MediaReleaseFacet[] categories, MediaReleaseFacet[] publishers, MediaReleaseFacet[] decades)
            : this(kinds, categories, publishers, decades, Array.Empty<MediaReleaseFacet>(), Array.Empty<MediaReleaseFacet>(), Array.Empty<MediaReleaseFacet>())
        {
        }

        /// <summary>
        /// Creates the counts, with the CPU, rating and genre groups.
        /// </summary>
        /// <param name="kinds">
        /// The kinds, in the fixed display order.
        /// </param>
        /// <param name="categories">
        /// The categories, most releases first.
        /// </param>
        /// <param name="publishers">
        /// The publishers, most releases first.
        /// </param>
        /// <param name="decades">
        /// The decades, oldest first.
        /// </param>
        /// <param name="cpus">
        /// The CPUs; empty when no release on the list names one, so a host leaves the group out.
        /// </param>
        /// <param name="ratings">
        /// The whole-star ratings, best first, the unrated last; empty when no release is rated.
        /// </param>
        /// <param name="genres">
        /// The genres, most releases first; empty when no release has one.
        /// </param>
        public MediaReleaseFacets(MediaReleaseFacet[] kinds, MediaReleaseFacet[] categories, MediaReleaseFacet[] publishers, MediaReleaseFacet[] decades, MediaReleaseFacet[] cpus, MediaReleaseFacet[] ratings, MediaReleaseFacet[] genres)
        {
            Kinds = kinds;
            Categories = categories;
            Publishers = publishers;
            Decades = decades;
            Cpus = cpus ?? Array.Empty<MediaReleaseFacet>();
            Ratings = ratings ?? Array.Empty<MediaReleaseFacet>();
            Genres = genres ?? Array.Empty<MediaReleaseFacet>();
        }

        /// <summary>
        /// The kinds, in the fixed display order.
        /// </summary>
        public MediaReleaseFacet[] Kinds { get; }

        /// <summary>
        /// The categories, most releases first.
        /// </summary>
        public MediaReleaseFacet[] Categories { get; }

        /// <summary>
        /// The publishers, most releases first.
        /// </summary>
        public MediaReleaseFacet[] Publishers { get; }

        /// <summary>
        /// The decades, oldest first.
        /// </summary>
        public MediaReleaseFacet[] Decades { get; }

        /// <summary>
        /// The CPUs; empty when no release on the list names one.
        /// </summary>
        public MediaReleaseFacet[] Cpus { get; }

        /// <summary>
        /// The whole-star ratings, best first, the unrated last; empty when no release is rated.
        /// </summary>
        public MediaReleaseFacet[] Ratings { get; }

        /// <summary>
        /// The genres, most releases first; empty when no release has one.
        /// </summary>
        public MediaReleaseFacet[] Genres { get; }

        /// <summary>
        /// The values of one group.
        /// </summary>
        /// <param name="group">
        /// The group.
        /// </param>
        /// <returns>
        /// Its counted values.
        /// </returns>
        public MediaReleaseFacet[] Of(MediaReleaseFacetGroup group)
        {
            switch (group)
            {
                case MediaReleaseFacetGroup.Kind: return Kinds;
                case MediaReleaseFacetGroup.Category: return Categories;
                case MediaReleaseFacetGroup.Publisher: return Publishers;
                case MediaReleaseFacetGroup.Cpu: return Cpus;
                case MediaReleaseFacetGroup.Rating: return Ratings;
                case MediaReleaseFacetGroup.Genre: return Genres;
                default: return Decades;
            }
        }
    }
}
