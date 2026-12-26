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
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// The Internet Archive software collections: search-first, one item per release, every file with an md5.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Verified by hand on 2026-10-31 against <c>softwarelibrary_apple</c> (32 131 items),
    /// <c>softwarelibrary_mac</c> (480) and <c>softwarelibrary_msdos</c> (23 217).
    /// </para>
    /// <para>
    /// Search is <c>GET advancedsearch.php</c> with the fields <c>q</c>, <c>fl[]</c>, <c>rows</c>, <c>page</c> and <c>output=json</c>.
    /// The reply is <c>response{ numFound, docs[] }</c>; a doc carries <c>identifier</c> and
    /// <c>title</c> always, and <c>year</c>, <c>date</c>, <c>creator</c> and <c>publisher</c> only
    /// sometimes. <c>year</c> came back as a JSON number, <c>date</c> as
    /// <c>"1983-01-01T00:00:00Z"</c>. Some items have no year or creator field and carry them in
    /// the title instead, in the <c>Title (1984)(Publisher)[cr]</c> style, so the title goes
    /// through <see cref="MediaFileNameParser"/> when a field is missing. Measured: two title words
    /// give 70 hits for Lode Runner with and without an explicit AND, so the space is an AND; the
    /// query here writes the AND out anyway rather than depend on the default.
    /// </para>
    /// <para>
    /// Files are <c>GET /metadata/identifier</c>: <c>metadata{ title, year, creator, date }</c>
    /// and <c>files[]{ name, source, format, size, md5 }</c>, where <c>size</c> is a STRING. In the
    /// three recorded items the image is a <c>source: original</c> file (<c>.dsk</c> with format
    /// "Unknown", or a <c>.zip</c> with format "ZIP"); everything else is pictures (cover,
    /// screenshots, animated GIF), their <c>derivative</c> thumbnails, the "Item Tile", the
    /// torrent and four "Metadata" files. The bytes are at <c>/download/identifier/name</c>.
    /// </para>
    /// <para>
    /// Every item in the software libraries carries <c>emulator_ext</c>, the extension of the file
    /// the archive's own emulator loads, and the search can return it. Measured 2026-10-31 on 500
    /// items per collection: the C64 library is all <c>d64</c>; the Apple II library is
    /// <c>woz</c>, <c>po</c>, <c>dsk</c> and <c>do</c>, with 77 items lacking the field; the Mac
    /// library is <c>img</c>, <c>dc42</c>, <c>dsk</c> and a few <c>hfv</c>; the MS-DOS library is
    /// <c>zip</c>. So a search reply types its releases at no extra request; an item without
    /// the field stays untyped until its files are listed.
    /// </para>
    /// <para>
    /// There is no folder tree to browse, and no index to keep: every search is a live query, so
    /// there is nothing to check for updates and nothing to type in the background.
    /// </para>
    /// <para>
    /// The search fails now and then: measured 2026-10-31, about 1 in 6 advancedsearch calls
    /// answered 502 or an empty body, and the same query asked again worked. A search is asked
    /// once more after <see cref="RetryPause"/>; a second failure is reported.
    /// </para>
    /// <para>
    /// The archive unpacks a zip or a 7z on its own servers: <c>/download/identifier/archive/</c>
    /// lists the members as an HTML table (one row per member: a link
    /// <c>//archive.org/download/identifier/archive/member</c> with the path inside the archive
    /// URL-encoded, then the date and a <c>td id="size"</c> cell with the bytes; a folder row has
    /// no link), and <c>/download/identifier/archive/member</c> serves one member. Measured
    /// 2026-10-31 on The Good Old Days collection: a <c>disk1.img</c> fetched that way had the
    /// SHA-1 the item's own <c>.nfo</c> prints. So a 7z needs no 7z reader here, and one member
    /// of a 100 MB TOSEC zip costs one small download. Members are listed for every 7z, and for
    /// a zip of <see cref="ArchiveListingThresholdBytes"/> or more; a small zip is downloaded
    /// whole and opened locally, as before.
    /// </para>
    /// </remarks>
    public sealed class InternetArchiveProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>; the root is a query fragment such as
        /// <c>collection:softwarelibrary_apple</c>.
        /// </summary>
        public const string Id = "internetarchive";

        private const string SearchUrl = "https://archive.org/advancedsearch.php";

        private const string MetadataUrl = "https://archive.org/metadata/";

        private const string DownloadUrl = "https://archive.org/download/";

        /// <summary>
        /// The fields asked for, and the order: most downloaded first, so a search with no words
        /// (the picker's first listing of a library) shows the well-known titles at the top.
        /// </summary>
        private const string SearchFields = "&fl[]=identifier&fl[]=title&fl[]=year&fl[]=date&fl[]=creator&fl[]=publisher&fl[]=emulator_ext&fl[]=emulator&fl[]=collection&sort[]=downloads+desc";

        /// <summary>
        /// Rows asked for when the query sets no limit.
        /// </summary>
        private const int DefaultRows = 100;

        /// <summary>
        /// The most rows one search asks for; a bigger limit is cut to this.
        /// </summary>
        private const int MaxRows = 500;

        /// <summary>
        /// The picture the archive's emulator page uses as the cover; offered first.
        /// </summary>
        private const string CoverFileName = "00_coverscreenshot.jpg";

        /// <summary>
        /// A zip of this size or more is not downloaded to look inside: its members are listed on
        /// the archive's servers and fetched one at a time. The TOSEC sets are 100 MB and more
        /// for thousands of inner zips; a plain release zip is well under a megabyte.
        /// </summary>
        public const long ArchiveListingThresholdBytes = 8L * 1024 * 1024;

        /// <summary>
        /// File formats that are the archive's own bookkeeping, never software.
        /// </summary>
        private static readonly string[] s_skipFormats = { "Metadata", "Item Tile", "Archive BitTorrent", "JPEG Thumb" };

        private readonly IMediaCatalogueTransport _transport;

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="transport">
        /// The HTTP seam.
        /// </param>
        public InternetArchiveProvider(IMediaCatalogueTransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "Internet Archive";

        /// <inheritdoc />
        public string HomePage => "https://archive.org/details/softwarelibrary";

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities =>
            MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Pictures | MediaCatalogueCapabilities.Checksums;

        /// <summary>
        /// How long to wait before the one retry of a failed search: two seconds. Tests set zero.
        /// </summary>
        public TimeSpan RetryPause { get; set; } = TimeSpan.FromSeconds(2);

        /// <inheritdoc />
        /// <exception cref="ArgumentException">
        /// Any value at all: this shape takes none.
        /// </exception>
        public void UseParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }
            if (parameters.Count > 0)
            {
                IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
                e.MoveNext();
                throw new ArgumentException(DisplayName + " takes no parameters; drop \"" + e.Current.Key + "\" from the entry for root " + root + ".", nameof(parameters));
            }
        }

        /// <inheritdoc />
        /// <exception cref="NotSupportedException">
        /// Always: the archive has no folder tree, only search.
        /// </exception>
        public MediaCatalogueFolder Browse(string root, string path)
        {
            throw new NotSupportedException("The Internet Archive has no folder tree to browse; search it instead.");
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            progress?.Invoke("Searching the Internet Archive", 0, 0);
            string json = FetchWithOneRetry(BuildSearchUrl(root, query));
            MediaCatalogueItem[] items = ParseSearch(root, json, out long found);
            progress?.Invoke("Showing " + items.Length.ToString(CultureInfo.InvariantCulture) + " of "
                + found.ToString(CultureInfo.InvariantCulture), items.Length, found);
            return items;
        }

        /// <inheritdoc />
        public MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item)
        {
            if (item.SingleFile != null)
            {
                return new MediaCatalogueRelease(item, new[] { item.SingleFile }, Array.Empty<MediaCatalogueFile>());
            }
            string json = _transport.GetText(MetadataUrl + Uri.EscapeDataString(item.Path));
            return WithArchiveMembers(ParseMetadata(item, json));
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            // Every archive file has an md5, so the shared step checks it before the rename.
            ProviderDownload.ToFile(_transport, file, destinationPath, progress);
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
            // Nothing is cached: each search is a live query, so there is no index to throw away.
        }

        /// <inheritdoc />
        public void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            // Nothing to build: every search is live.
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] UntypedItems(string root)
        {
            // No index: the search reply types each item through emulator_ext; the rest are typed
            // on demand when their files are listed.
            return Array.Empty<MediaCatalogueItem>();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
            // Nothing to write to: the next search asks the archive again and gets emulator_ext.
        }

        /// <inheritdoc />
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            // Every search is live, so there is never a stale copy to bring up to date.
            return 0;
        }

        /// <inheritdoc />
        public DateTime? IndexCheckedAtUtc(string root)
        {
            return null;
        }

        /// <summary>
        /// Says whether a file's members are listed on the archive's servers instead of the whole
        /// archive being downloaded: every 7z, and a zip of <see cref="ArchiveListingThresholdBytes"/>
        /// or more.
        /// </summary>
        /// <param name="file">
        /// A file of a release.
        /// </param>
        /// <returns>
        /// True when the members are listed.
        /// </returns>
        public static bool ListsMembersOnTheServer(MediaCatalogueFile file)
        {
            if (file == null)
            {
                throw new ArgumentNullException(nameof(file));
            }
            return file.Extension == "7z" || (file.IsZip && file.SizeBytes >= ArchiveListingThresholdBytes);
        }

        /// <summary>
        /// Reads the archive's listing of a zip or 7z: one file per member, with its size and the
        /// URL that serves it alone. Folder rows (no link) and links outside the archive are skipped.
        /// </summary>
        /// <param name="identifier">
        /// The item id.
        /// </param>
        /// <param name="archiveName">
        /// The archive file's name in the item.
        /// </param>
        /// <param name="html">
        /// The page at <c>/download/identifier/archive/</c>.
        /// </param>
        /// <returns>
        /// The members; the path is <c>identifier/archive/member</c>, with the member path decoded.
        /// </returns>
        public static MediaCatalogueFile[] ParseArchiveListing(string identifier, string archiveName, string html)
        {
            if (html == null)
            {
                throw new ArgumentNullException(nameof(html));
            }
            string prefix = "//archive.org/download/" + identifier + "/" + archiveName + "/";
            string anchor = "<a href=\"" + prefix;
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            int at = 0;
            while (true)
            {
                int a = html.IndexOf(anchor, at, StringComparison.Ordinal);
                if (a < 0)
                {
                    break;
                }
                int hrefStart = a + 9;
                int hrefEnd = html.IndexOf('"', hrefStart);
                if (hrefEnd < 0)
                {
                    break;
                }
                at = hrefEnd;
                string href = html.Substring(hrefStart, hrefEnd - hrefStart);
                string encoded = href.Substring(prefix.Length);
                if (encoded.Length == 0 || encoded.EndsWith("/", StringComparison.Ordinal))
                {
                    continue;
                }
                string member = Uri.UnescapeDataString(encoded);

                // The size cell of the same row: the digits after the next td id="size", if it
                // comes before the next row starts.
                long size = -1;
                int rowEnd = html.IndexOf("<tr>", hrefEnd, StringComparison.Ordinal);
                int sizeTag = html.IndexOf("<td id=\"size\">", hrefEnd, StringComparison.Ordinal);
                if (sizeTag >= 0 && (rowEnd < 0 || sizeTag < rowEnd))
                {
                    int s = sizeTag + 14;
                    int e = s;
                    while (e < html.Length && char.IsDigit(html[e]))
                    {
                        e++;
                    }
                    if (e > s)
                    {
                        size = long.Parse(html.AsSpan(s, e - s), NumberStyles.None, CultureInfo.InvariantCulture);
                    }
                }
                files.Add(new MediaCatalogueFile(Id, identifier + "/" + archiveName + "/" + member, LastSegment(member), size, null, "https:" + href));
            }
            return files.ToArray();
        }

        /// <summary>
        /// Builds the search query text: the machine's root, software only, and every query word
        /// as a required title word.
        /// </summary>
        /// <remarks>
        /// A word keeps only its letters and digits, lowercased. That removes the query language's
        /// own characters (quotes, brackets, colons, <c>*</c>) so user text can never change the
        /// query's shape, and lowercase keeps a typed <c>AND</c> or <c>OR</c> a plain word.
        /// <para>
        /// A root of more than one term is put in brackets. Without them a root such as
        /// <c>subject:a OR subject:b</c> would read <c>subject:a OR subject:b AND mediatype:software</c>,
        /// which the search takes as "b and software, a optional", not "a or b, and software".
        /// </para>
        /// </remarks>
        /// <param name="root">
        /// The machine's declared root, for example <c>collection:softwarelibrary_mac</c>.
        /// </param>
        /// <param name="query">
        /// The user's query.
        /// </param>
        /// <returns>
        /// The query text, not yet URL-encoded.
        /// </returns>
        public static string BuildQueryText(string root, MediaCatalogueQuery query)
        {
            StringBuilder sb = new StringBuilder(root.Length + 64);
            string trimmed = root.Trim();
            if (trimmed.IndexOf(' ') >= 0)
            {
                sb.Append('(').Append(trimmed).Append(')');
            }
            else
            {
                sb.Append(trimmed);
            }
            sb.Append(" AND mediatype:software");
            int written = 0;
            string[] words = query.Words;
            for (int i = 0; i < words.Length; i++)
            {
                string word = CleanWord(words[i]);
                if (word.Length == 0)
                {
                    continue;
                }
                sb.Append(written == 0 ? " AND title:(" : " AND ");
                sb.Append(word);
                written++;
            }
            if (written > 0)
            {
                sb.Append(')');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Builds the full search URL.
        /// </summary>
        /// <param name="root">
        /// The machine's declared root.
        /// </param>
        /// <param name="query">
        /// The user's query; <see cref="MediaCatalogueQuery.MaxResults"/> sets the rows, 0 means the default.
        /// </param>
        /// <returns>
        /// The absolute URL.
        /// </returns>
        public static string BuildSearchUrl(string root, MediaCatalogueQuery query)
        {
            int rows = query.MaxResults > 0 ? Math.Min(query.MaxResults, MaxRows) : DefaultRows;
            return SearchUrl + "?q=" + Uri.EscapeDataString(BuildQueryText(root, query)) + SearchFields
                + "&rows=" + rows.ToString(CultureInfo.InvariantCulture) + "&page=1&output=json";
        }

        /// <summary>
        /// Builds the download URL of one file in an item, encoding each path segment and keeping the slashes.
        /// </summary>
        /// <param name="identifier">
        /// The item identifier.
        /// </param>
        /// <param name="fileName">
        /// The file name from the metadata; may contain folders.
        /// </param>
        /// <returns>
        /// The absolute URL.
        /// </returns>
        public static string BuildDownloadUrl(string identifier, string fileName)
        {
            StringBuilder sb = new StringBuilder(DownloadUrl.Length + identifier.Length + fileName.Length * 2);
            sb.Append(DownloadUrl).Append(Uri.EscapeDataString(identifier)).Append('/');
            string[] segments = fileName.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append('/');
                }
                sb.Append(Uri.EscapeDataString(segments[i]));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Parses a search reply.
        /// </summary>
        /// <param name="root">
        /// The root the search ran under.
        /// </param>
        /// <param name="json">
        /// The reply body.
        /// </param>
        /// <param name="found">
        /// Receives the archive's total hit count, which can be more than the rows returned.
        /// </param>
        /// <returns>
        /// One item per doc that has an identifier.
        /// </returns>
        public static MediaCatalogueItem[] ParseSearch(string root, string json, out long found)
        {
            found = 0;
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("response", out JsonElement response) || response.ValueKind != JsonValueKind.Object)
            {
                return items.ToArray();
            }
            if (response.TryGetProperty("numFound", out JsonElement n) && n.ValueKind == JsonValueKind.Number)
            {
                found = n.GetInt64();
            }
            if (!response.TryGetProperty("docs", out JsonElement docs) || docs.ValueKind != JsonValueKind.Array)
            {
                return items.ToArray();
            }

            JsonElement.ArrayEnumerator e = docs.EnumerateArray();
            while (e.MoveNext())
            {
                JsonElement d = e.Current;
                string? identifier = ReadText(d, "identifier");
                if (string.IsNullOrEmpty(identifier))
                {
                    continue;
                }
                string title = (ReadText(d, "title") ?? identifier).Trim();
                string publisher = (ReadText(d, "creator") ?? ReadText(d, "publisher") ?? string.Empty).Trim();
                int year = YearOf(d, "year");
                if (year == 0)
                {
                    year = YearOf(d, "date");
                }
                string flags = string.Empty;

                // "Championship Lode Runner (1984)(Broderbund)[cr]" has no year or creator field.
                // The parse is only trusted when it finds a plain year group, so a title such as
                // "Revenge of Lode Runner (1986 Mad Man hack)" is left exactly as written.
                if (year == 0 || publisher.Length == 0)
                {
                    MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(title, stripExtension: false);
                    if (parsed.Year != 0 && parsed.Title.Length > 0)
                    {
                        title = parsed.Title;
                        year = year != 0 ? year : parsed.Year;
                        publisher = publisher.Length > 0 ? publisher : parsed.Publisher;
                        flags = parsed.Flags;
                    }
                }

                // The emulator the archive runs the item in names the machine it was made for; the
                // service turns it into a model and a CPU through the media metadata file.
                string emulator = ReadEmulator(d);
                MediaReleaseDetails? details = emulator.Length == 0 ? null : new MediaReleaseDetails(emulator, string.Empty, string.Empty, null, null);
                items.Add(new MediaCatalogueItem(Id, root, identifier, title, publisher, year, flags, null, ReadExtensions(d), null, ReadCategory(d), details));
            }
            return items.ToArray();
        }

        /// <summary>
        /// Reads the item's <c>emulator</c> field: the archive's name for the emulator its page
        /// runs the item in, such as <c>pce-macplus</c> or <c>vmac-colormac</c>.
        /// </summary>
        /// <param name="doc">
        /// One search result.
        /// </param>
        /// <returns>
        /// The name, lowercase, or empty when the item has none.
        /// </returns>
        /// <remarks>
        /// Measured 2026-10-31 on all 481 items of <c>softwarelibrary_mac</c>: pce-macplus 178,
        /// vmac-colormac 154, macplus 133, mac128 5, pce-macclassic 4, pce-macse 3, maciici 1,
        /// none 3. Each name is a configuration in the archive's <c>emularity_engine_v1</c> item
        /// whose <c>name</c> says the machine (<c>vmac-colormac.json</c>: "MacII vMac emulation").
        /// </remarks>
        public static string ReadEmulator(JsonElement doc)
        {
            if (!doc.TryGetProperty("emulator", out JsonElement v))
            {
                return string.Empty;
            }
            if (v.ValueKind == JsonValueKind.String)
            {
                return (v.GetString() ?? string.Empty).Trim().ToLowerInvariant();
            }
            if (v.ValueKind == JsonValueKind.Array)
            {
                // A list is rare; the first entry is the one the item's page starts.
                JsonElement.ArrayEnumerator e = v.EnumerateArray();
                if (e.MoveNext() && e.Current.ValueKind == JsonValueKind.String)
                {
                    return (e.Current.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// Reads the item's <c>emulator_ext</c> field as the release's known media file types.
        /// </summary>
        /// <param name="doc">
        /// One search result.
        /// </param>
        /// <returns>
        /// The lowercase extensions without the dot, or null when the item has no such field.
        /// </returns>
        public static string[]? ReadExtensions(JsonElement doc)
        {
            if (!doc.TryGetProperty("emulator_ext", out JsonElement v))
            {
                return null;
            }
            List<string> list = new List<string>(2);
            if (v.ValueKind == JsonValueKind.String)
            {
                AddExtension(list, v.GetString());
            }
            else if (v.ValueKind == JsonValueKind.Array)
            {
                JsonElement.ArrayEnumerator e = v.EnumerateArray();
                while (e.MoveNext())
                {
                    if (e.Current.ValueKind == JsonValueKind.String)
                    {
                        AddExtension(list, e.Current.GetString());
                    }
                }
            }
            return list.Count == 0 ? null : list.ToArray();
        }

        /// <summary>
        /// Reads what sort of software an item is from the sub-collections it sits in.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Measured 2026-10-31: every library is split into sub-collections whose id ends in the
        /// kind, and every item lists them in its <c>collection</c> field, for example
        /// <c>softwarelibrary_c64_games</c>, <c>zx_spectrum_library_covertapes</c>,
        /// <c>softwarelibrary_msdos_apps</c>. Only the endings in the table below are read; an id
        /// that ends in anything else (a person's favourites list <c>fav-name</c>, a series such
        /// as <c>softwarelibrary_c64_boulderdash</c>) says nothing about the kind and is skipped.
        /// </para>
        /// <para>
        /// The first id with a known ending wins, in the order the archive lists them.
        /// </para>
        /// </remarks>
        /// <param name="doc">
        /// One search result.
        /// </param>
        /// <returns>
        /// The category word, such as Games or Demos, or empty when no sub-collection says.
        /// </returns>
        public static string ReadCategory(JsonElement doc)
        {
            if (!doc.TryGetProperty("collection", out JsonElement v))
            {
                return string.Empty;
            }
            if (v.ValueKind == JsonValueKind.String)
            {
                return CategoryOfCollection(v.GetString());
            }
            if (v.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }
            JsonElement.ArrayEnumerator e = v.EnumerateArray();
            while (e.MoveNext())
            {
                if (e.Current.ValueKind != JsonValueKind.String)
                {
                    continue;
                }
                string category = CategoryOfCollection(e.Current.GetString());
                if (category.Length > 0)
                {
                    return category;
                }
            }
            return string.Empty;
        }

        /// <summary>
        /// The category word for one collection id, from its last <c>_</c> part.
        /// </summary>
        /// <param name="collection">
        /// A collection id such as <c>softwarelibrary_c64_games</c>.
        /// </param>
        /// <returns>
        /// The category word, or empty when the ending is not a known kind.
        /// </returns>
        public static string CategoryOfCollection(string? collection)
        {
            if (string.IsNullOrEmpty(collection) || collection.StartsWith("fav-", StringComparison.Ordinal))
            {
                return string.Empty;
            }
            int underscore = collection.LastIndexOf('_');
            string ending = underscore >= 0 ? collection.Substring(underscore + 1) : collection;
            switch (ending.ToLowerInvariant())
            {
                case "games": return "Games";
                case "demos": return "Demos";
                case "demoscene": return "Demos";
                case "applications": return "Applications";
                case "apps": return "Applications";
                case "educational": return "Educational";
                case "covertapes": return "Cover tapes";
                case "musicdisks": return "Music disks";
                case "diskmags": return "Disk magazines";
                case "cracks": return "Cracks";
                case "compilations": return "Compilations";
                case "shareware": return "Shareware";
                case "utilities": return "Utilities";
                default: return string.Empty;
            }
        }

        private static void AddExtension(List<string> list, string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }
            // One Mac item writes ".img" with the dot; the rest write "img".
            string e = raw.Trim().TrimStart('.').ToLowerInvariant();
            if (e.Length > 0 && !list.Contains(e))
            {
                list.Add(e);
            }
        }

        /// <summary>
        /// Parses an item's metadata reply into its software files and its pictures.
        /// </summary>
        /// <remarks>
        /// Kept as software: every <c>source: original</c> file that is not a picture and not one of
        /// the archive's bookkeeping formats. Kept as pictures: original pictures, cover first;
        /// thumbnails and the item tile are dropped. An unknown identifier answers <c>{}</c>, which
        /// gives an empty release.
        /// </remarks>
        /// <param name="item">
        /// The item the reply belongs to; its path is the identifier.
        /// </param>
        /// <param name="json">
        /// The reply body.
        /// </param>
        /// <returns>
        /// The release.
        /// </returns>
        public static MediaCatalogueRelease ParseMetadata(MediaCatalogueItem item, string json)
        {
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            List<MediaCatalogueFile> pictures = new List<MediaCatalogueFile>();
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("files", out JsonElement entries) || entries.ValueKind != JsonValueKind.Array)
            {
                return new MediaCatalogueRelease(item, files.ToArray(), pictures.ToArray());
            }

            string identifier = item.Path;
            JsonElement.ArrayEnumerator e = entries.EnumerateArray();
            while (e.MoveNext())
            {
                JsonElement f = e.Current;
                string? name = ReadText(f, "name");
                if (string.IsNullOrEmpty(name) || ReadText(f, "source") != "original" || IsSkippedFormat(ReadText(f, "format")))
                {
                    continue;
                }
                if (name.StartsWith("__ia_thumb", StringComparison.Ordinal))
                {
                    continue;
                }

                long size = -1;
                string? sizeText = ReadText(f, "size");
                if (sizeText != null && long.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out long parsedSize))
                {
                    size = parsedSize;
                }
                MediaCatalogueFile file = new MediaCatalogueFile(Id, identifier + "/" + name, LastSegment(name), size,
                    ReadText(f, "md5"), BuildDownloadUrl(identifier, name));

                if (!file.IsPicture)
                {
                    files.Add(file);
                }
                else if (name == CoverFileName)
                {
                    pictures.Insert(0, file);
                }
                else
                {
                    pictures.Add(file);
                }
            }
            return new MediaCatalogueRelease(item, files.ToArray(), pictures.ToArray());
        }

        /// <summary>
        /// Adds the members of every archive file that the archive lists on its servers.
        /// </summary>
        /// <param name="release">
        /// The release as its metadata gave it.
        /// </param>
        /// <returns>
        /// The same release, or one with the members added after the archive files.
        /// </returns>
        private MediaCatalogueRelease WithArchiveMembers(MediaCatalogueRelease release)
        {
            List<MediaCatalogueFile>? all = null;
            for (int i = 0; i < release.Files.Length; i++)
            {
                MediaCatalogueFile archive = release.Files[i];
                if (!ListsMembersOnTheServer(archive))
                {
                    continue;
                }
                string html = _transport.GetText(archive.DownloadUrl + "/");
                MediaCatalogueFile[] members = ParseArchiveListing(release.Item.Path, archive.FileName, html);
                if (members.Length == 0)
                {
                    continue;
                }
                if (all == null)
                {
                    all = new List<MediaCatalogueFile>(release.Files);
                }
                all.AddRange(members);
            }
            return all == null ? release : new MediaCatalogueRelease(release.Item, all.ToArray(), release.Pictures);
        }

        /// <summary>
        /// Gets a search page, and once more after <see cref="RetryPause"/> when the first answer
        /// is an HTTP failure or an empty body. A second failure is reported.
        /// </summary>
        /// <param name="url">
        /// The search URL.
        /// </param>
        /// <returns>
        /// The JSON text.
        /// </returns>
        private string FetchWithOneRetry(string url)
        {
            try
            {
                string text = _transport.GetText(url);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
            catch (HttpRequestException)
            {
                // The one retry below; its failure is the one reported.
            }
            Thread.Sleep(RetryPause);
            string again = _transport.GetText(url);
            if (string.IsNullOrWhiteSpace(again))
            {
                throw new InvalidDataException("The Internet Archive answered with an empty body twice for " + url);
            }
            return again;
        }

        private static string CleanWord(string word)
        {
            StringBuilder sb = new StringBuilder(word.Length);
            for (int i = 0; i < word.Length; i++)
            {
                char c = word[i];
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        private static bool IsSkippedFormat(string? format)
        {
            if (format == null)
            {
                return false;
            }
            for (int i = 0; i < s_skipFormats.Length; i++)
            {
                if (s_skipFormats[i] == format)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A year from a field that may be a number (<c>1986</c>), a string (<c>"1986"</c>) or a date
        /// (<c>"1983-01-01T00:00:00Z"</c>); 0 when it is missing or not 1970 to 2099, the same range
        /// the name parser uses.
        /// </summary>
        private static int YearOf(JsonElement element, string name)
        {
            if (!element.TryGetProperty(name, out JsonElement v))
            {
                return 0;
            }
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int number))
            {
                return number >= 1970 && number <= 2099 ? number : 0;
            }
            string? text = ReadText(element, name);
            if (text == null || text.Length < 4)
            {
                return 0;
            }
            int value = 0;
            for (int i = 0; i < 4; i++)
            {
                char c = text[i];
                if (c < '0' || c > '9')
                {
                    return 0;
                }
                value = value * 10 + (c - '0');
            }
            return value >= 1970 && value <= 2099 ? value : 0;
        }

        /// <summary>
        /// A field as text: a string as it is, the first string of an array (the archive sends
        /// some fields, such as <c>collection</c>, as arrays, so every field is read this way), or a number's digits. Null when missing or of another kind.
        /// </summary>
        private static string? ReadText(JsonElement element, string name)
        {
            if (!element.TryGetProperty(name, out JsonElement v))
            {
                return null;
            }
            switch (v.ValueKind)
            {
                case JsonValueKind.String:
                    return v.GetString();
                case JsonValueKind.Number:
                    return v.GetRawText();
                case JsonValueKind.Array:
                    JsonElement.ArrayEnumerator e = v.EnumerateArray();
                    while (e.MoveNext())
                    {
                        if (e.Current.ValueKind == JsonValueKind.String)
                        {
                            return e.Current.GetString();
                        }
                    }
                    return null;
                default:
                    return null;
            }
        }

        private static string LastSegment(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }
    }
}
