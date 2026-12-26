//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// The ratings of one platform from one ratings database, kept as a JSON file, and the lookup
    /// that finds a release's entry by its title and year.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sites and ratings databases spell titles differently ("The Last Ninja" against
    /// "Last Ninja, The", "Spy vs Spy" against "Spy vs. Spy"), so both sides are reduced by
    /// <see cref="NormaliseTitle"/> before they are compared. The database's alternate names are
    /// keys too.
    /// </para>
    /// <para>
    /// A title alone is not enough: "Elite" or "Tetris" exist as several different games. The rule,
    /// so a wrong rating is never shown as if it were right:
    ///  - when both years are known they must be at most one year apart;
    ///  - an entry with no year is taken only when it is the only entry with that title;
    ///  - a release with no year is matched only when exactly one entry has its title;
    ///  - of several entries that pass, the one with the most votes wins.
    /// </para>
    /// <para>
    /// Files live at <c>ratings/database/platform.json</c> inside the catalogue cache folder
    /// (<see cref="PathFor"/>), next to the site indexes.
    /// </para>
    /// </remarks>
    public sealed class MediaRatingIndex
    {
        private const int FormatVersion = 1;

        private const string RatingsFolderName = "ratings";

        private readonly Dictionary<string, List<MediaRatingEntry>> _byTitle = new Dictionary<string, List<MediaRatingEntry>>(StringComparer.Ordinal);

        private readonly List<MediaRatingEntry> _entries = new List<MediaRatingEntry>();

        /// <summary>
        /// Creates an empty index.
        /// </summary>
        /// <param name="database">
        /// The ratings database id, such as <c>launchbox</c>.
        /// </param>
        /// <param name="platform">
        /// The platform as that database names it, such as <c>Commodore 64</c>.
        /// </param>
        public MediaRatingIndex(string database, string platform)
        {
            Database = database ?? throw new ArgumentNullException(nameof(database));
            Platform = platform ?? throw new ArgumentNullException(nameof(platform));
        }

        /// <summary>
        /// The ratings database id.
        /// </summary>
        public string Database { get; }

        /// <summary>
        /// The platform as the database names it.
        /// </summary>
        public string Platform { get; }

        /// <summary>
        /// When the index was built from the database, or <see cref="DateTime.MinValue"/>.
        /// </summary>
        public DateTime BuiltUtc { get; set; }

        /// <summary>
        /// The entries, in the order they were added.
        /// </summary>
        public IReadOnlyList<MediaRatingEntry> Entries => _entries;

        /// <summary>
        /// The folder the ratings indexes live in: <c>ratings</c> inside the catalogue cache.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder, normally <see cref="MediaCatalogueRegistry.DefaultCacheDirectory"/>.
        /// </param>
        /// <returns>
        /// The folder; not created here.
        /// </returns>
        public static string DirectoryIn(string cacheDirectory)
        {
            return Path.Combine(cacheDirectory, RatingsFolderName);
        }

        /// <summary>
        /// The file of one database's ratings for one platform.
        /// </summary>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <param name="database">
        /// The database id.
        /// </param>
        /// <param name="platform">
        /// The platform as that database names it; <c>Dragon 32/64</c> becomes <c>dragon-32-64.json</c>.
        /// </param>
        /// <returns>
        /// The path.
        /// </returns>
        public static string PathFor(string cacheDirectory, string database, string platform)
        {
            return Path.Combine(DirectoryIn(cacheDirectory), SafeName(database), SafeName(platform) + ".json");
        }

        /// <summary>
        /// Reduces a title to the form two spellings of it share: lower case, no accents, no
        /// bracketed tags, no leading or trailing "the", "and" for an ampersand, letters and digits only.
        /// </summary>
        /// <param name="title">
        /// The title as a site or database writes it.
        /// </param>
        /// <returns>
        /// The key; empty when nothing is left.
        /// </returns>
        public static string NormaliseTitle(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return string.Empty;
            }
            string decomposed = title.Normalize(NormalizationForm.FormD);
            StringBuilder words = new StringBuilder(decomposed.Length + 8);
            int depth = 0;
            for (int i = 0; i < decomposed.Length; i++)
            {
                char c = decomposed[i];
                if (c == '(' || c == '[')
                {
                    depth++;
                    continue;
                }
                if (c == ')' || c == ']')
                {
                    if (depth > 0)
                    {
                        depth--;
                    }
                    continue;
                }
                if (depth > 0 || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }
                if (c == '&')
                {
                    words.Append(" and ");
                }
                else if (char.IsLetterOrDigit(c))
                {
                    words.Append(char.ToLowerInvariant(c));
                }
                else if (c == '\'')
                {
                    // "Pac-Man's" and "Pac-Mans" are one title; an apostrophe splits no word.
                }
                else
                {
                    words.Append(' ');
                }
            }
            string[] parts = words.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int first = 0;
            int last = parts.Length;
            if (last - first > 1 && parts[first] == "the")
            {
                first++;
            }
            if (last - first > 1 && parts[last - 1] == "the")
            {
                last--;
            }
            StringBuilder key = new StringBuilder(title.Length);
            for (int i = first; i < last; i++)
            {
                key.Append(parts[i]);
            }
            return key.ToString();
        }

        /// <summary>
        /// Reads an index file.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <returns>
        /// The index.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the file is not a ratings index of this version.
        /// </exception>
        public static MediaRatingIndex Load(string path)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement top = doc.RootElement;
            if (!top.TryGetProperty("version", out JsonElement v) || v.ValueKind != JsonValueKind.Number || v.GetInt32() != FormatVersion)
            {
                throw new InvalidDataException(path + " is not a version " + FormatVersion.ToString(CultureInfo.InvariantCulture) + " ratings index.");
            }
            MediaRatingIndex index = new MediaRatingIndex(Text(top, "database"), Text(top, "platform"));
            if (DateTime.TryParse(Text(top, "builtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime built))
            {
                index.BuiltUtc = built;
            }
            JsonElement.ArrayEnumerator e = top.GetProperty("entries").EnumerateArray();
            while (e.MoveNext())
            {
                JsonElement it = e.Current;
                MediaRating? rating = null;
                if (it.TryGetProperty("score", out JsonElement score) && score.ValueKind == JsonValueKind.Number)
                {
                    rating = new MediaRating(score.GetDouble(), Number(it, "votes"), index.Database, it.GetProperty("sourceScore").GetDouble(), Text(it, "id"));
                }
                index.Add(new MediaRatingEntry(Text(it, "title"), Texts(it, "alternates"), Number(it, "year"), rating, Texts(it, "genres"), Text(it, "id")));
            }
            return index;
        }

        /// <summary>
        /// Adds an entry under its title and each of its alternate names.
        /// </summary>
        /// <param name="entry">
        /// The entry.
        /// </param>
        public void Add(MediaRatingEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }
            _entries.Add(entry);
            AddKey(NormaliseTitle(entry.Title), entry);
            for (int i = 0; i < entry.Alternates.Length; i++)
            {
                AddKey(NormaliseTitle(entry.Alternates[i]), entry);
            }
        }

        /// <summary>
        /// Finds the entry for a release, by the rule in the remarks.
        /// </summary>
        /// <param name="title">
        /// The release's title as its site writes it.
        /// </param>
        /// <param name="year">
        /// The release's year, or 0.
        /// </param>
        /// <param name="entry">
        /// The entry found.
        /// </param>
        /// <returns>
        /// False when no entry is a safe match.
        /// </returns>
        public bool TryFind(string title, int year, out MediaRatingEntry? entry)
        {
            entry = null;
            string key = NormaliseTitle(title);
            if (key.Length == 0 || !_byTitle.TryGetValue(key, out List<MediaRatingEntry>? all))
            {
                return false;
            }
            if (year <= 0 || all.Count == 1)
            {
                if (all.Count != 1)
                {
                    return false;
                }
                MediaRatingEntry only = all[0];
                if (year > 0 && only.Year > 0 && Math.Abs(only.Year - year) > 1)
                {
                    return false;
                }
                entry = only;
                return true;
            }
            for (int i = 0; i < all.Count; i++)
            {
                MediaRatingEntry e = all[i];
                if (e.Year <= 0 || Math.Abs(e.Year - year) > 1)
                {
                    continue;
                }
                if (entry == null || Votes(e) > Votes(entry))
                {
                    entry = e;
                }
            }
            return entry != null;
        }

        /// <summary>
        /// Writes the index to its file, through a temporary file so a reader never sees half of it.
        /// </summary>
        /// <param name="path">
        /// The file; its folder is created.
        /// </param>
        public void Save(string path)
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string temp = path + ".tmp";
            using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (Utf8JsonWriter w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = false }))
            {
                w.WriteStartObject();
                w.WriteNumber("version", FormatVersion);
                w.WriteString("database", Database);
                w.WriteString("platform", Platform);
                w.WriteString("builtUtc", BuiltUtc.ToString("o", CultureInfo.InvariantCulture));
                w.WriteStartArray("entries");
                for (int i = 0; i < _entries.Count; i++)
                {
                    MediaRatingEntry e = _entries[i];
                    w.WriteStartObject();
                    w.WriteString("title", e.Title);
                    if (e.Year > 0)
                    {
                        w.WriteNumber("year", e.Year);
                    }
                    if (e.Rating != null)
                    {
                        w.WriteNumber("score", Math.Round(e.Rating.Score, 2));
                        w.WriteNumber("votes", e.Rating.Votes);
                        w.WriteNumber("sourceScore", Math.Round(e.Rating.SourceScore, 4));
                    }
                    w.WriteString("id", e.SourceId);
                    WriteTexts(w, "genres", e.Genres);
                    WriteTexts(w, "alternates", e.Alternates);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            File.Move(temp, path, overwrite: true);
        }

        private void AddKey(string key, MediaRatingEntry entry)
        {
            if (key.Length == 0)
            {
                return;
            }
            if (!_byTitle.TryGetValue(key, out List<MediaRatingEntry>? list))
            {
                list = new List<MediaRatingEntry>(1);
                _byTitle[key] = list;
            }
            // An alternate name that equals the title must not count the entry twice.
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], entry))
                {
                    return;
                }
            }
            list.Add(entry);
        }

        private static int Votes(MediaRatingEntry e)
        {
            return e.Rating != null ? e.Rating.Votes : -1;
        }

        private static string SafeName(string name)
        {
            StringBuilder b = new StringBuilder(name.Length);
            bool dash = false;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c < 128 && char.IsLetterOrDigit(c))
                {
                    b.Append(char.ToLowerInvariant(c));
                    dash = false;
                }
                else if (!dash && b.Length > 0)
                {
                    b.Append('-');
                    dash = true;
                }
            }
            if (b.Length > 0 && b[b.Length - 1] == '-')
            {
                b.Length--;
            }
            return b.Length > 0 ? b.ToString() : "unnamed";
        }

        private static void WriteTexts(Utf8JsonWriter w, string name, string[] values)
        {
            if (values.Length == 0)
            {
                return;
            }
            w.WriteStartArray(name);
            for (int i = 0; i < values.Length; i++)
            {
                w.WriteStringValue(values[i]);
            }
            w.WriteEndArray();
        }

        private static string Text(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        }

        private static int Number(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
        }

        private static string[] Texts(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out JsonElement v) || v.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<string>();
            }
            string[] list = new string[v.GetArrayLength()];
            int at = 0;
            JsonElement.ArrayEnumerator a = v.EnumerateArray();
            while (a.MoveNext())
            {
                list[at++] = a.Current.GetString() ?? string.Empty;
            }
            return list;
        }
    }
}
