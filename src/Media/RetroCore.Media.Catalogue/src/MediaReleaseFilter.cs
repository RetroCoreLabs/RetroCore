//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// The filters a host offers beside a list of online releases: kind (disk, tape, cartridge,
    /// program), category (games, demos, applications), publisher and decade, each with how many
    /// releases it covers, and the test whether one release passes the ticked filters.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Lives here, not in a UI, so every host (the Avalonia picker, an SDL overlay, the Cli) filters
    /// the same way. Decided 2026-10-31 when Ronny asked for filters by category, producer and
    /// kind in the picker.
    /// </para>
    /// <para>
    /// Inside one group the ticked values are alternatives (Disk or Tape); between groups they all
    /// have to hold (Disk and Games and the 1980s). A group with nothing ticked does not filter.
    /// The counts are over the whole list, so a value never disappears while the user ticks others.
    /// </para>
    /// </remarks>
    public sealed class MediaReleaseFilter
    {
        private readonly MediaPickRequest _request;

        private readonly HashSet<string> _kinds = new HashSet<string>(StringComparer.Ordinal);

        private readonly HashSet<string> _categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _publishers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<int> _decades = new HashSet<int>();

        private readonly HashSet<string> _cpus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _ratings = new HashSet<string>(StringComparer.Ordinal);

        private readonly HashSet<string> _genres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The kind word for a release nobody has looked at yet.
        /// </summary>
        public const string KindNotLookedAt = "?";

        /// <summary>
        /// The kind word for a zip whose content is not known until it is downloaded.
        /// </summary>
        public const string KindZip = "zip";

        /// <summary>
        /// The kind word for media this machine has no slot for.
        /// </summary>
        public const string KindOther = "other";

        /// <summary>
        /// The rating value for a release no ratings database has scored.
        /// </summary>
        public const string NotRated = "";

        /// <summary>
        /// Creates an empty filter for one picker row.
        /// </summary>
        /// <param name="request">
        /// What the row takes; it decides which kind each release is and whether it fits.
        /// </param>
        public MediaReleaseFilter(MediaPickRequest request)
        {
            _request = request ?? throw new ArgumentNullException(nameof(request));
        }

        /// <summary>
        /// True when no value is ticked in any group, so every release passes.
        /// </summary>
        public bool IsEmpty => _kinds.Count == 0 && _categories.Count == 0 && _publishers.Count == 0 && _decades.Count == 0
            && _cpus.Count == 0 && _ratings.Count == 0 && _genres.Count == 0;

        /// <summary>
        /// Gives the short kind word for a release, the same word the list shows as its badge.
        /// </summary>
        /// <param name="request">
        /// What the row takes.
        /// </param>
        /// <param name="item">
        /// The release.
        /// </param>
        /// <param name="fits">
        /// Receives true when the row can take the release, or might after a zip is unpacked.
        /// </param>
        /// <returns>
        /// "Disk", "Tape", "Cartridge", "Hard disk" or "Program" from the machine's own slots;
        /// <see cref="KindZip"/>, <see cref="KindOther"/>, or <see cref="KindNotLookedAt"/>.
        /// </returns>
        public static string KindOf(MediaPickRequest request, MediaCatalogueItem item, out bool fits)
        {
            string[]? known = item.KnownExtensions;
            if (known == null)
            {
                fits = false;
                return KindNotLookedAt;
            }
            if (MediaTypeMap.IsArchiveOnly(known))
            {
                fits = true;
                return KindZip;
            }
            if (request.TypeMap != null && request.TypeMap.TryClassify(known, out MachineMediaType category))
            {
                fits = category == request.Category;
                return MediaTypeMap.Label(category);
            }
            // No machine map (a picker opened without a machine instance): the row's own extensions decide.
            for (int i = 0; i < known.Length; i++)
            {
                if (request.Accepts(known[i]))
                {
                    fits = true;
                    return MediaTypeMap.Label(request.Category);
                }
            }
            fits = false;
            return KindOther;
        }

        /// <summary>
        /// The words a host shows for a kind in its filter list.
        /// </summary>
        /// <param name="kind">
        /// A kind word from <see cref="KindOf"/>.
        /// </param>
        /// <returns>
        /// The label, for example "Not looked at yet" for <see cref="KindNotLookedAt"/>.
        /// </returns>
        public static string KindLabel(string kind)
        {
            switch (kind)
            {
                case KindNotLookedAt: return "Not looked at yet";
                case KindZip: return "Zip (opened on download)";
                case KindOther: return "Other kinds";
                default: return kind;
            }
        }

        /// <summary>
        /// The decade a year falls in: 1984 gives 1980, 0 (unknown) gives 0.
        /// </summary>
        /// <param name="year">
        /// The year, or 0.
        /// </param>
        /// <returns>
        /// The first year of the decade, or 0.
        /// </returns>
        public static int DecadeOf(int year)
        {
            return year <= 0 ? 0 : year / 10 * 10;
        }

        /// <summary>
        /// The rating value of a release: its score in whole stars, 0 to 5, or <see cref="NotRated"/>.
        /// </summary>
        /// <param name="item">
        /// The release.
        /// </param>
        /// <returns>
        /// The stars as text ("4" for a score of 80 to 99), or the empty string when unrated.
        /// </returns>
        public static string RatingOf(MediaCatalogueItem item)
        {
            MediaRating? r = item.Details.Rating;
            if (r == null)
            {
                return NotRated;
            }
            int stars = (int)Math.Floor(r.Score / 20.0);
            if (stars > 5)
            {
                stars = 5;
            }
            return stars.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Counts, for a list of releases, every value of every filter group.
        /// </summary>
        /// <param name="items">
        /// The releases on screen before filtering.
        /// </param>
        /// <returns>
        /// The counts, each group ordered the way a host lists it.
        /// </returns>
        public MediaReleaseFacets Count(MediaCatalogueItem[] items)
        {
            Dictionary<string, int> kinds = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> categories = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> publishers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> decades = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> cpus = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> ratings = new Dictionary<string, int>(StringComparer.Ordinal);
            Dictionary<string, int> genres = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            bool anyCpu = false;
            bool anyRating = false;
            bool anyGenre = false;
            for (int i = 0; i < items.Length; i++)
            {
                MediaCatalogueItem it = items[i];
                Bump(kinds, KindOf(_request, it, out _));
                Bump(categories, it.Category);
                Bump(publishers, it.Publisher.Trim());
                Bump(decades, DecadeOf(it.Year).ToString(CultureInfo.InvariantCulture));
                MediaReleaseDetails d = it.Details;
                anyCpu |= d.Cpu.Length > 0;
                Bump(cpus, d.Cpu);
                string rating = RatingOf(it);
                anyRating |= rating.Length > 0;
                Bump(ratings, rating);
                if (d.Genres.Length == 0)
                {
                    Bump(genres, string.Empty);
                }
                for (int g = 0; g < d.Genres.Length; g++)
                {
                    anyGenre = true;
                    Bump(genres, d.Genres[g]);
                }
            }
            // A group only some sites can fill is left out when nothing on the list fills it, so a
            // C64 list does not offer a CPU filter with one value, "CPU not stated".
            return new MediaReleaseFacets(
                OrderKinds(kinds),
                OrderByCount(categories),
                OrderByCount(publishers),
                OrderDecades(decades),
                anyCpu ? OrderByCount(cpus, "CPU not stated") : Array.Empty<MediaReleaseFacet>(),
                anyRating ? OrderRatings(ratings) : Array.Empty<MediaReleaseFacet>(),
                anyGenre ? OrderByCount(genres, "Genre not stated") : Array.Empty<MediaReleaseFacet>());
        }

        /// <summary>
        /// Ticks or clears one kind.
        /// </summary>
        /// <param name="kind">
        /// A kind word from <see cref="KindOf"/>.
        /// </param>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void SetKind(string kind, bool on)
        {
            Set(_kinds, kind, on);
        }

        /// <summary>
        /// Ticks or clears one category; the empty string stands for "no category".
        /// </summary>
        /// <param name="category">
        /// The category.
        /// </param>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void SetCategory(string category, bool on)
        {
            Set(_categories, category, on);
        }

        /// <summary>
        /// Ticks or clears one publisher; the empty string stands for "publisher not known".
        /// </summary>
        /// <param name="publisher">
        /// The publisher.
        /// </param>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void SetPublisher(string publisher, bool on)
        {
            Set(_publishers, publisher, on);
        }

        /// <summary>
        /// Ticks or clears one decade; 0 stands for "year not known".
        /// </summary>
        /// <param name="decade">
        /// The first year of the decade, as <see cref="DecadeOf"/> gives it.
        /// </param>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void SetDecade(int decade, bool on)
        {
            if (on)
            {
                _decades.Add(decade);
            }
            else
            {
                _decades.Remove(decade);
            }
        }

        /// <summary>
        /// True when a value is ticked.
        /// </summary>
        /// <param name="group">
        /// The group the value is in.
        /// </param>
        /// <param name="value">
        /// The value as the facets give it.
        /// </param>
        /// <returns>
        /// True when ticked.
        /// </returns>
        public bool IsSet(MediaReleaseFacetGroup group, string value)
        {
            switch (group)
            {
                case MediaReleaseFacetGroup.Kind: return _kinds.Contains(value);
                case MediaReleaseFacetGroup.Category: return _categories.Contains(value);
                case MediaReleaseFacetGroup.Publisher: return _publishers.Contains(value);
                case MediaReleaseFacetGroup.Decade: return _decades.Contains(ParseDecade(value));
                case MediaReleaseFacetGroup.Cpu: return _cpus.Contains(value);
                case MediaReleaseFacetGroup.Rating: return _ratings.Contains(value);
                case MediaReleaseFacetGroup.Genre: return _genres.Contains(value);
                default: return false;
            }
        }

        /// <summary>
        /// Ticks or clears a value in any group, by the value text the facets give.
        /// </summary>
        /// <param name="group">
        /// The group.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="on">
        /// True to tick it.
        /// </param>
        public void Set(MediaReleaseFacetGroup group, string value, bool on)
        {
            switch (group)
            {
                case MediaReleaseFacetGroup.Kind: SetKind(value, on); break;
                case MediaReleaseFacetGroup.Category: SetCategory(value, on); break;
                case MediaReleaseFacetGroup.Publisher: SetPublisher(value, on); break;
                case MediaReleaseFacetGroup.Decade: SetDecade(ParseDecade(value), on); break;
                case MediaReleaseFacetGroup.Cpu: Set(_cpus, value, on); break;
                case MediaReleaseFacetGroup.Rating: Set(_ratings, value, on); break;
                case MediaReleaseFacetGroup.Genre: Set(_genres, value, on); break;
            }
        }

        /// <summary>
        /// Clears every ticked value.
        /// </summary>
        public void Clear()
        {
            _kinds.Clear();
            _categories.Clear();
            _publishers.Clear();
            _decades.Clear();
            _cpus.Clear();
            _ratings.Clear();
            _genres.Clear();
        }

        /// <summary>
        /// True when a release passes every group that has something ticked.
        /// </summary>
        /// <param name="item">
        /// The release.
        /// </param>
        /// <returns>
        /// True when it is to be shown.
        /// </returns>
        public bool Matches(MediaCatalogueItem item)
        {
            if (_kinds.Count > 0 && !_kinds.Contains(KindOf(_request, item, out _)))
            {
                return false;
            }
            if (_categories.Count > 0 && !_categories.Contains(item.Category))
            {
                return false;
            }
            if (_publishers.Count > 0 && !_publishers.Contains(item.Publisher.Trim()))
            {
                return false;
            }
            if (_decades.Count > 0 && !_decades.Contains(DecadeOf(item.Year)))
            {
                return false;
            }
            if (_cpus.Count > 0 && !_cpus.Contains(item.Details.Cpu))
            {
                return false;
            }
            if (_ratings.Count > 0 && !_ratings.Contains(RatingOf(item)))
            {
                return false;
            }
            if (_genres.Count > 0 && !HasGenre(item.Details.Genres))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// The releases of a list that pass, in their order.
        /// </summary>
        /// <param name="items">
        /// The list.
        /// </param>
        /// <returns>
        /// The releases shown; the same array when nothing is ticked.
        /// </returns>
        public MediaCatalogueItem[] Apply(MediaCatalogueItem[] items)
        {
            if (IsEmpty)
            {
                return items;
            }
            List<MediaCatalogueItem> kept = new List<MediaCatalogueItem>(items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                if (Matches(items[i]))
                {
                    kept.Add(items[i]);
                }
            }
            return kept.ToArray();
        }

        private bool HasGenre(string[] genres)
        {
            if (genres.Length == 0)
            {
                return _genres.Contains(string.Empty);
            }
            for (int i = 0; i < genres.Length; i++)
            {
                if (_genres.Contains(genres[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static MediaReleaseFacet[] OrderRatings(Dictionary<string, int> counts)
        {
            // Best first, then the releases nobody has scored.
            List<MediaReleaseFacet> list = new List<MediaReleaseFacet>(counts.Count);
            for (int stars = 5; stars >= 0; stars--)
            {
                string key = stars.ToString(CultureInfo.InvariantCulture);
                if (counts.TryGetValue(key, out int n))
                {
                    list.Add(new MediaReleaseFacet(key, stars == 1 ? "1 star" : key + " stars", n));
                }
            }
            if (counts.TryGetValue(NotRated, out int unrated))
            {
                list.Add(new MediaReleaseFacet(NotRated, "Not rated", unrated));
            }
            return list.ToArray();
        }

        private static int ParseDecade(string value)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) ? d : 0;
        }

        private static void Set(HashSet<string> set, string value, bool on)
        {
            if (on)
            {
                set.Add(value ?? string.Empty);
            }
            else
            {
                set.Remove(value ?? string.Empty);
            }
        }

        private static void Bump(Dictionary<string, int> counts, string value)
        {
            counts.TryGetValue(value, out int n);
            counts[value] = n + 1;
        }

        private static MediaReleaseFacet[] OrderKinds(Dictionary<string, int> counts)
        {
            // A fixed order that reads well: what a machine mounts first, then the uncertain ones.
            string[] order = { "Disk", "Tape", "Cartridge", "Program", "Hard disk", KindZip, KindOther, KindNotLookedAt };
            List<MediaReleaseFacet> list = new List<MediaReleaseFacet>(counts.Count);
            for (int i = 0; i < order.Length; i++)
            {
                if (counts.TryGetValue(order[i], out int n))
                {
                    list.Add(new MediaReleaseFacet(order[i], KindLabel(order[i]), n));
                    counts.Remove(order[i]);
                }
            }
            MediaReleaseFacet[] rest = OrderByCount(counts);
            for (int i = 0; i < rest.Length; i++)
            {
                list.Add(rest[i]);
            }
            return list.ToArray();
        }

        private static MediaReleaseFacet[] OrderByCount(Dictionary<string, int> counts)
        {
            return OrderByCount(counts, "Not stated");
        }

        private static MediaReleaseFacet[] OrderByCount(Dictionary<string, int> counts, string emptyLabel)
        {
            List<MediaReleaseFacet> list = new List<MediaReleaseFacet>(counts.Count);
            Dictionary<string, int>.Enumerator e = counts.GetEnumerator();
            while (e.MoveNext())
            {
                string value = e.Current.Key;
                list.Add(new MediaReleaseFacet(value, value.Length == 0 ? emptyLabel : value, e.Current.Value));
            }
            // Most releases first; equal counts alphabetical, and "Not stated" always last.
            list.Sort(CompareByCount);
            return list.ToArray();
        }

        private static int CompareByCount(MediaReleaseFacet a, MediaReleaseFacet b)
        {
            bool aEmpty = a.Value.Length == 0;
            bool bEmpty = b.Value.Length == 0;
            if (aEmpty != bEmpty)
            {
                return aEmpty ? 1 : -1;
            }
            int byCount = b.Count.CompareTo(a.Count);
            return byCount != 0 ? byCount : string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
        }

        private static MediaReleaseFacet[] OrderDecades(Dictionary<string, int> counts)
        {
            List<MediaReleaseFacet> list = new List<MediaReleaseFacet>(counts.Count);
            Dictionary<string, int>.Enumerator e = counts.GetEnumerator();
            while (e.MoveNext())
            {
                int decade = ParseDecade(e.Current.Key);
                list.Add(new MediaReleaseFacet(e.Current.Key, decade == 0 ? "Year not stated" : decade.ToString(CultureInfo.InvariantCulture) + "s", e.Current.Value));
            }
            list.Sort(CompareDecades);
            return list.ToArray();
        }

        private static int CompareDecades(MediaReleaseFacet a, MediaReleaseFacet b)
        {
            int da = ParseDecade(a.Value);
            int db = ParseDecade(b.Value);
            // Unknown years last, the rest oldest first.
            if ((da == 0) != (db == 0))
            {
                return da == 0 ? 1 : -1;
            }
            return da.CompareTo(db);
        }
    }
}
