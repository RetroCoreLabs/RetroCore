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
using System.IO.Compression;
using System.Xml;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Ratings
{
    /// <summary>
    /// Turns the LaunchBox Games Database download (<c>Metadata.zip</c>) into one
    /// <see cref="MediaRatingIndex"/> per platform the shared metadata names.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The download is about 109 MB zipped and holds <c>Metadata.xml</c> (about 517 MB, read
    /// 2026-10-31). Its top-level records, counted on that copy: 190154 <c>Game</c>,
    /// 71546 <c>GameAlternateName</c>, 1349209 <c>GameImage</c> and a few hundred platform and
    /// emulator records. It is read with one forward-only <see cref="XmlReader"/> pass, so memory
    /// stays at the size of the kept platforms, never the size of the file.
    /// </para>
    /// <para>
    /// The fields used, as they appear in a <c>Game</c>:
    ///  - <c>Name</c>: the title; it can carry trailing spaces and non-breaking spaces, which are trimmed.
    ///  - <c>ReleaseYear</c>, or the first four digits of <c>ReleaseDate</c> (written yyyy-mm-dd).
    ///  - <c>CommunityRating</c>: 0 to 5 in steps that need not be whole; stored as a score of 0 to 100.
    ///  - <c>CommunityRatingCount</c>: the number of votes; an entry with 0 votes has no rating.
    ///  - <c>Genres</c>: separated by semicolons ("Quiz; Strategy").
    ///  - <c>Platform</c> and <c>DatabaseID</c>.
    /// A <c>GameAlternateName</c> carries <c>AlternateName</c> and the <c>DatabaseID</c> of its game.
    /// </para>
    /// <para>
    /// LaunchBox has no CPU field, and its "Apple Mac OS" platform also holds modern Mac OS X
    /// titles, so it rates Mac releases but says nothing about which Mac can run them.
    /// </para>
    /// </remarks>
    public static class LaunchBoxRatingsImporter
    {
        /// <summary>
        /// The database id the indexes are written under.
        /// </summary>
        public const string DatabaseId = "launchbox";

        private const string MetadataEntryName = "Metadata.xml";

        /// <summary>
        /// Reads <c>Metadata.xml</c> from the downloaded zip.
        /// </summary>
        /// <param name="zipPath">
        /// The <c>Metadata.zip</c> file.
        /// </param>
        /// <param name="platforms">
        /// The LaunchBox platform names to keep.
        /// </param>
        /// <returns>
        /// One index per kept platform that has at least one title, by platform name.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// When the zip has no <c>Metadata.xml</c>.
        /// </exception>
        public static Dictionary<string, MediaRatingIndex> ImportZip(string zipPath, ICollection<string> platforms)
        {
            using ZipArchive zip = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry? entry = zip.GetEntry(MetadataEntryName);
            if (entry == null)
            {
                throw new InvalidDataException(zipPath + " has no " + MetadataEntryName + "; it is not the LaunchBox metadata download.");
            }
            using Stream xml = entry.Open();
            return Import(xml, platforms);
        }

        /// <summary>
        /// Reads a <c>Metadata.xml</c> stream.
        /// </summary>
        /// <param name="xml">
        /// The XML.
        /// </param>
        /// <param name="platforms">
        /// The LaunchBox platform names to keep.
        /// </param>
        /// <returns>
        /// One index per kept platform that has at least one title, by platform name.
        /// </returns>
        public static Dictionary<string, MediaRatingIndex> Import(Stream xml, ICollection<string> platforms)
        {
            if (xml == null)
            {
                throw new ArgumentNullException(nameof(xml));
            }
            if (platforms == null)
            {
                throw new ArgumentNullException(nameof(platforms));
            }
            HashSet<string> wanted = new HashSet<string>(platforms, StringComparer.Ordinal);
            List<Game> games = new List<Game>();
            Dictionary<string, List<string>> alternates = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            XmlReaderSettings settings = new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit };
            using (XmlReader r = XmlReader.Create(xml, settings))
            {
                r.MoveToContent();
                // Stand on the first record inside the LaunchBox element.
                if (!r.Read())
                {
                    return new Dictionary<string, MediaRatingIndex>(StringComparer.Ordinal);
                }
                while (!r.EOF)
                {
                    if (r.NodeType != XmlNodeType.Element || r.Depth != 1)
                    {
                        r.Read();
                        continue;
                    }
                    if (r.Name == "Game")
                    {
                        Game g = ReadGame(r);
                        if (wanted.Contains(g.Platform) && g.Name.Length > 0)
                        {
                            games.Add(g);
                        }
                    }
                    else if (r.Name == "GameAlternateName")
                    {
                        ReadAlternate(r, alternates);
                    }
                    else
                    {
                        r.Skip();
                    }
                }
            }
            Dictionary<string, MediaRatingIndex> result = new Dictionary<string, MediaRatingIndex>(StringComparer.Ordinal);
            DateTime now = DateTime.UtcNow;
            for (int i = 0; i < games.Count; i++)
            {
                Game g = games[i];
                if (!result.TryGetValue(g.Platform, out MediaRatingIndex? index))
                {
                    index = new MediaRatingIndex(DatabaseId, g.Platform) { BuiltUtc = now };
                    result[g.Platform] = index;
                }
                string[] alt = alternates.TryGetValue(g.Id, out List<string>? names) ? names.ToArray() : Array.Empty<string>();
                MediaRating? rating = g.Votes > 0 && g.HasRating ? new MediaRating(g.Rating * 20.0, g.Votes, DatabaseId, g.Rating, g.Id) : null;
                index.Add(new MediaRatingEntry(g.Name, alt, g.Year, rating, g.Genres, g.Id));
            }
            return result;
        }

        /// <summary>
        /// Writes each index to its file under the cache folder.
        /// </summary>
        /// <param name="indexes">
        /// The indexes from <see cref="Import"/>.
        /// </param>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <returns>
        /// The files written.
        /// </returns>
        public static List<string> Save(Dictionary<string, MediaRatingIndex> indexes, string cacheDirectory)
        {
            List<string> written = new List<string>(indexes.Count);
            Dictionary<string, MediaRatingIndex>.Enumerator e = indexes.GetEnumerator();
            while (e.MoveNext())
            {
                string path = MediaRatingIndex.PathFor(cacheDirectory, DatabaseId, e.Current.Key);
                e.Current.Value.Save(path);
                written.Add(path);
            }
            return written;
        }

        /// <summary>
        /// Imports every platform the media metadata names a LaunchBox name for, writes the files
        /// under the cache folder and says what was written and which names LaunchBox lacks.
        /// </summary>
        /// <param name="zipPath">
        /// The downloaded <c>Metadata.zip</c>.
        /// </param>
        /// <param name="metadata">
        /// The media metadata; each platform's <c>ratings.launchbox</c> name is imported.
        /// </param>
        /// <param name="cacheDirectory">
        /// The catalogue cache folder.
        /// </param>
        /// <returns>
        /// What was written, platform by platform.
        /// </returns>
        public static MediaRatingsImport ImportForMetadata(string zipPath, MediaMetadata metadata, string cacheDirectory)
        {
            if (metadata == null)
            {
                throw new ArgumentNullException(nameof(metadata));
            }
            if (string.IsNullOrEmpty(cacheDirectory))
            {
                throw new ArgumentException("A ratings import needs the catalogue cache folder.", nameof(cacheDirectory));
            }
            // Several platforms share one LaunchBox name (the three PC/ATs are all MS-DOS): read it once.
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            List<string> ordered = new List<string>();
            for (int i = 0; i < metadata.Platforms.Count; i++)
            {
                string? n = metadata.Platforms[i].RatingsName(DatabaseId);
                if (!string.IsNullOrEmpty(n) && names.Add(n))
                {
                    ordered.Add(n);
                }
            }
            long started = Environment.TickCount64;
            Dictionary<string, MediaRatingIndex> indexes = ImportZip(zipPath, names);
            List<string> written = Save(indexes, cacheDirectory);
            MediaRatingsImport result = new MediaRatingsImport(DatabaseId);
            for (int i = 0; i < written.Count; i++)
            {
                MediaRatingIndex index = MediaRatingIndex.Load(written[i]);
                int rated = 0;
                for (int j = 0; j < index.Entries.Count; j++)
                {
                    if (index.Entries[j].Rating != null)
                    {
                        rated++;
                    }
                }
                result.AddPlatform(index.Platform, index.Entries.Count, rated, written[i], new FileInfo(written[i]).Length);
            }
            for (int i = 0; i < ordered.Count; i++)
            {
                if (!indexes.ContainsKey(ordered[i]))
                {
                    result.AddMissing(ordered[i]);
                }
            }
            result.ElapsedMilliseconds = Environment.TickCount64 - started;
            return result;
        }

        private static Game ReadGame(XmlReader r)
        {
            Game g = new Game();
            using (XmlReader sub = r.ReadSubtree())
            {
                sub.Read();
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == 1)
                    {
                        // Each field read leaves the reader on the node after it.
                        ReadField(sub, g);
                    }
                    else
                    {
                        sub.Read();
                    }
                }
            }
            r.Read();
            return g;
        }

        private static void ReadField(XmlReader sub, Game g)
        {
            switch (sub.Name)
            {
                case "Name": g.Name = Clean(sub.ReadElementContentAsString()); return;
                case "Platform": g.Platform = sub.ReadElementContentAsString(); return;
                case "DatabaseID": g.Id = sub.ReadElementContentAsString().Trim(); return;
                case "ReleaseYear": g.Year = Year(sub.ReadElementContentAsString(), g.Year); return;
                case "ReleaseDate":
                    int y = Year(sub.ReadElementContentAsString(), 0);
                    if (g.Year == 0)
                    {
                        g.Year = y;
                    }
                    return;
                case "CommunityRating":
                    g.HasRating = double.TryParse(sub.ReadElementContentAsString(), NumberStyles.Float, CultureInfo.InvariantCulture, out g.Rating) && g.Rating >= 0 && g.Rating <= 5;
                    return;
                case "CommunityRatingCount":
                    int.TryParse(sub.ReadElementContentAsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out g.Votes);
                    return;
                case "Genres": g.Genres = SplitGenres(sub.ReadElementContentAsString()); return;
                default:
                    sub.Skip();
                    return;
            }
        }

        private static void ReadAlternate(XmlReader r, Dictionary<string, List<string>> alternates)
        {
            string name = string.Empty;
            string id = string.Empty;
            using (XmlReader sub = r.ReadSubtree())
            {
                sub.Read();
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Depth == 1)
                    {
                        if (sub.Name == "AlternateName")
                        {
                            name = Clean(sub.ReadElementContentAsString());
                        }
                        else if (sub.Name == "DatabaseID")
                        {
                            id = sub.ReadElementContentAsString().Trim();
                        }
                        else
                        {
                            sub.Skip();
                        }
                    }
                    else
                    {
                        sub.Read();
                    }
                }
            }
            r.Read();
            if (name.Length == 0 || id.Length == 0)
            {
                return;
            }
            if (!alternates.TryGetValue(id, out List<string>? list))
            {
                list = new List<string>(1);
                alternates[id] = list;
            }
            list.Add(name);
        }

        private static string Clean(string text)
        {
            // LaunchBox names carry non-breaking spaces ("Infotech Manitoba") and trailing spaces.
            return text.Replace((char)0x00A0, ' ').Trim();
        }

        private static int Year(string text, int otherwise)
        {
            text = text.Trim();
            if (text.Length >= 4 && int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int y) && y > 1900)
            {
                return y;
            }
            return otherwise;
        }

        private static string[] SplitGenres(string text)
        {
            string[] parts = text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return parts;
        }

        /// <summary>
        /// One game record while it is read.
        /// </summary>
        private sealed class Game
        {
            public string Name = string.Empty;

            public string Platform = string.Empty;

            public string Id = string.Empty;

            public int Year;

            public double Rating;

            public bool HasRating;

            public int Votes;

            public string[] Genres = Array.Empty<string>();
        }
    }
}
