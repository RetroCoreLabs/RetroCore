//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Puts a list of releases in one of the <see cref="MediaReleaseSort"/> orders.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives here, not in a UI, so every host sorts the same way (Ronny, 2026-10-31: "be able to
    /// sort games by rating per category"). The sort is stable: releases that compare equal keep
    /// the order the sites listed them in, so a re-sort never shuffles the list.
    /// </para>
    /// <para>
    /// Works on an array of indexes and compares through it, so a list of tens of thousands of
    /// releases is sorted with one small allocation and no copies of the releases.
    /// </para>
    /// </remarks>
    public static class MediaReleaseOrder
    {
        /// <summary>
        /// The releases in the asked order.
        /// </summary>
        /// <param name="items">
        /// The releases; not changed.
        /// </param>
        /// <param name="sort">
        /// The order.
        /// </param>
        /// <returns>
        /// A new array in that order; the same array for <see cref="MediaReleaseSort.AsListed"/>.
        /// </returns>
        public static MediaCatalogueItem[] Sort(MediaCatalogueItem[] items, MediaReleaseSort sort)
        {
            if (items == null)
            {
                throw new ArgumentNullException(nameof(items));
            }
            if (sort == MediaReleaseSort.AsListed || items.Length < 2)
            {
                return items;
            }
            int[] order = new int[items.Length];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
            }
            Comparer cmp = new Comparer(items, sort);
            Array.Sort(order, cmp.Compare);
            MediaCatalogueItem[] sorted = new MediaCatalogueItem[items.Length];
            for (int i = 0; i < order.Length; i++)
            {
                sorted[i] = items[order[i]];
            }
            return sorted;
        }

        /// <summary>
        /// Compares two releases by rating: best score first, then more votes, unrated last.
        /// </summary>
        /// <param name="a">
        /// One release.
        /// </param>
        /// <param name="b">
        /// The other.
        /// </param>
        /// <returns>
        /// Less than zero when <paramref name="a"/> goes first.
        /// </returns>
        public static int CompareRating(MediaCatalogueItem a, MediaCatalogueItem b)
        {
            MediaRating? ra = a.Details.Rating;
            MediaRating? rb = b.Details.Rating;
            if (ra == null || rb == null)
            {
                return ra == null ? (rb == null ? 0 : 1) : -1;
            }
            int c = rb.Score.CompareTo(ra.Score);
            return c != 0 ? c : rb.Votes.CompareTo(ra.Votes);
        }

        private static int CompareTextEmptyLast(string a, string b)
        {
            a = a.Trim();
            b = b.Trim();
            if (a.Length == 0 || b.Length == 0)
            {
                return a.Length == 0 ? (b.Length == 0 ? 0 : 1) : -1;
            }
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Compares two indexes through the releases they point at; the index itself breaks a tie,
        /// which makes <see cref="Array.Sort{T}(T[], Comparison{T})"/> stable.
        /// </summary>
        private sealed class Comparer
        {
            private readonly MediaCatalogueItem[] _items;

            private readonly MediaReleaseSort _sort;

            public Comparer(MediaCatalogueItem[] items, MediaReleaseSort sort)
            {
                _items = items;
                _sort = sort;
            }

            public int Compare(int x, int y)
            {
                MediaCatalogueItem a = _items[x];
                MediaCatalogueItem b = _items[y];
                int c;
                switch (_sort)
                {
                    case MediaReleaseSort.Title:
                        c = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
                        break;
                    case MediaReleaseSort.Year:
                        c = a.Year <= 0 || b.Year <= 0 ? (a.Year <= 0 ? (b.Year <= 0 ? 0 : 1) : -1) : a.Year.CompareTo(b.Year);
                        break;
                    case MediaReleaseSort.Rating:
                        c = CompareRating(a, b);
                        break;
                    case MediaReleaseSort.CategoryThenRating:
                        c = CompareTextEmptyLast(a.Category, b.Category);
                        if (c == 0)
                        {
                            c = CompareRating(a, b);
                        }
                        break;
                    case MediaReleaseSort.Publisher:
                        c = CompareTextEmptyLast(a.Publisher, b.Publisher);
                        break;
                    default:
                        c = 0;
                        break;
                }
                return c != 0 ? c : x.CompareTo(y);
            }
        }
    }
}
