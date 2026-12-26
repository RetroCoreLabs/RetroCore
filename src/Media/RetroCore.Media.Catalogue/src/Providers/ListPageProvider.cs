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
using System.Net;
using System.Text.Json;
using System.Threading;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// A site that lists its files on one page, or in a few list files: the links of an HTML
    /// page (Stairway to Hell's disk list, a wiki page of disks), or the rows of a CSV file (the
    /// SidecarTridge Atari ST floppy database).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The root is the address of the first list. Its layout is given by the settings in
    /// <see cref="ListPageSettings"/>, and whatever they leave out is found from the page itself
    /// (<see cref="Detect"/>): HTML or not, the CSV separator, the column holding the path and the
    /// one holding the title. So a site can be added with its address alone, and the Sites window
    /// shows what was found before it is saved.
    /// </para>
    /// <para>
    /// Every list is read once and kept as an index on disk, like the folder index. A link or a
    /// path is a release when it ends in a media extension (or one of the declared
    /// <c>extensions</c>) and lies under the base address; the release's path is its part after
    /// the base, so its first folder (a publisher on Stairway to Hell) is what Browse shows.
    /// A link with a query or a fragment is never a file.
    /// </para>
    /// <para>
    /// Measured 2026-11-01: Stairway to Hell's <c>bbc/archive/diskimages/reclist.php</c>, sorted by
    /// name and filtered to <c>.zip</c>, links 1 608 zips, each holding one <c>.ssd</c> disk. The SidecarTridge database is the
    /// files <c>db/a.csv</c> to <c>db/z.csv</c>, <c>db/0.csv</c> to <c>db/9.csv</c> and
    /// <c>db/_.csv</c> (the newest 300 again), rows of <c>name; status; description; tags;
    /// group; path</c> split by semicolons, each path relative to the site's root; its own
    /// repository says so. The same path read twice is kept once.
    /// </para>
    /// </remarks>
    public sealed class ListPageProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>; the root is the first list's address.
        /// </summary>
        public const string Id = "listpage";

        /// <summary>
        /// The wait between two list files when the site names none: one second.
        /// </summary>
        public static readonly TimeSpan DefaultPagePause = TimeSpan.FromSeconds(1);

        // How many rows the CSV layout is found from.
        private const int DetectRows = 50;

        private readonly object _lock = new object();

        private readonly Dictionary<string, List<MediaCatalogueItem>> _indexes = new Dictionary<string, List<MediaCatalogueItem>>(StringComparer.Ordinal);

        private readonly Dictionary<string, DateTime> _checkedAt = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        private readonly Dictionary<string, ListPageSettings> _settings = new Dictionary<string, ListPageSettings>(StringComparer.Ordinal);

        private readonly IMediaCatalogueTransport _transport;

        private readonly string _cacheDirectory;

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="transport">
        /// The HTTP seam.
        /// </param>
        /// <param name="cacheDirectory">
        /// Where indexes are kept between runs.
        /// </param>
        public ListPageProvider(IMediaCatalogueTransport transport, string cacheDirectory)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _cacheDirectory = cacheDirectory ?? throw new ArgumentNullException(nameof(cacheDirectory));
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "List page";

        /// <inheritdoc />
        /// <remarks>
        /// A shape, not one site: the root itself is the page.
        /// </remarks>
        public string HomePage => string.Empty;

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities =>
            MediaCatalogueCapabilities.Browse | MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Indexed;

        /// <summary>
        /// The wait between two list files for a root with no <c>pause</c> setting. Tests set zero.
        /// </summary>
        public TimeSpan PagePause { get; set; } = DefaultPagePause;

        /// <summary>
        /// Finds what the declared settings leave out from the text of one list.
        /// </summary>
        /// <remarks>
        /// The rules:
        ///  - layout: a text whose first character is a tag, or that holds an HTML element, is a page of links; anything else is CSV.
        ///  - separator: of semicolon, tab, bar and comma, the one found the same number of times (more than none) on the most rows, quoted text not counted.
        ///  - path column: the column whose cells most often end in a media extension.
        ///  - title column: the first other column with text in most rows.
        /// </remarks>
        /// <param name="text">
        /// The list's text.
        /// </param>
        /// <param name="declared">
        /// The settings as given; never changed.
        /// </param>
        /// <returns>
        /// A copy with every gap filled; a column stays 0 when nothing fits.
        /// </returns>
        public static ListPageSettings Detect(string text, ListPageSettings declared)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }
            ListPageSettings s = (declared ?? throw new ArgumentNullException(nameof(declared))).Copy();
            if (!s.Layout.HasValue)
            {
                s.Layout = LooksLikeHtml(text) ? ListPageLayout.Links : ListPageLayout.Csv;
            }
            if (s.Layout.Value != ListPageLayout.Csv)
            {
                return s;
            }
            string[] lines = FirstLines(text, DetectRows);
            if (s.Separator == '\0')
            {
                s.Separator = DetectSeparator(lines);
            }
            if (s.PathColumn == 0 || s.TitleColumn == 0)
            {
                List<string[]> rows = new List<string[]>(lines.Length);
                for (int i = 0; i < lines.Length; i++)
                {
                    rows.Add(SplitCsvRow(lines[i], s.Separator));
                }
                if (s.PathColumn == 0)
                {
                    s.PathColumn = DetectPathColumn(rows, s.OnlyExtensions);
                }
                if (s.TitleColumn == 0)
                {
                    s.TitleColumn = DetectTitleColumn(rows, s.PathColumn);
                }
            }
            return s;
        }

        /// <summary>
        /// Reads one list into releases, finding what the settings leave out.
        /// </summary>
        /// <param name="root">
        /// The root the releases belong to.
        /// </param>
        /// <param name="pageUrl">
        /// The address the list was read from; links are relative to it.
        /// </param>
        /// <param name="text">
        /// The list's text.
        /// </param>
        /// <param name="declared">
        /// The settings as given.
        /// </param>
        /// <param name="used">
        /// The settings with every gap filled, as they were used.
        /// </param>
        /// <returns>
        /// One release per media file under the base address, in list order.
        /// </returns>
        public static MediaCatalogueItem[] Parse(string root, string pageUrl, string text, ListPageSettings declared, out ListPageSettings used)
        {
            used = Detect(text, declared);
            string baseUrl = BaseFor(root, used);
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            if (used.Layout == ListPageLayout.Links)
            {
                ParseLinks(root, baseUrl, pageUrl, text, used.OnlyExtensions, items);
            }
            else
            {
                ParseCsv(root, baseUrl, text, used, items);
            }
            return items.ToArray();
        }

        /// <summary>
        /// The address a root's paths are relative to: the declared base, else the first list's folder.
        /// </summary>
        /// <param name="root">
        /// The root, the first list's address.
        /// </param>
        /// <param name="settings">
        /// The root's settings.
        /// </param>
        /// <returns>
        /// An absolute address ending in a slash.
        /// </returns>
        public static string BaseFor(string root, ListPageSettings settings)
        {
            if (settings != null && settings.BaseUrl.Length > 0)
            {
                return settings.BaseUrl;
            }
            Uri uri = new Uri(root);
            string left = uri.GetLeftPart(UriPartial.Path);
            return left.Substring(0, left.LastIndexOf('/') + 1);
        }

        /// <summary>
        /// Splits one CSV row: fields in double quotes may hold the separator, and a doubled quote is one quote.
        /// </summary>
        /// <param name="line">
        /// The row, without its line end.
        /// </param>
        /// <param name="separator">
        /// The separator.
        /// </param>
        /// <returns>
        /// The fields, trimmed, quotes removed.
        /// </returns>
        public static string[] SplitCsvRow(string line, char separator)
        {
            List<string> fields = new List<string>();
            System.Text.StringBuilder sb = new System.Text.StringBuilder(line.Length);
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                else if (c == '"')
                {
                    quoted = true;
                }
                else if (c == separator)
                {
                    fields.Add(sb.ToString().Trim());
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }
            fields.Add(sb.ToString().Trim());
            return fields.ToArray();
        }

        /// <summary>
        /// Reads a list from the site and gives what it holds, for the Sites window's preview.
        /// Nothing is kept.
        /// </summary>
        /// <param name="url">
        /// The list's address.
        /// </param>
        /// <param name="declared">
        /// The settings as given so far.
        /// </param>
        /// <param name="used">
        /// The settings with every gap filled.
        /// </param>
        /// <returns>
        /// The releases on that one list.
        /// </returns>
        public MediaCatalogueItem[] Preview(string url, ListPageSettings declared, out ListPageSettings used)
        {
            string text = _transport.GetText(url);
            return Parse(url, url, text, declared, out used);
        }

        /// <inheritdoc />
        public void UseParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
            ListPageSettings s = ListPageSettings.FromParameters(root, parameters);
            lock (_lock)
            {
                _settings[root] = s;
            }
        }

        /// <inheritdoc />
        public MediaCatalogueFolder Browse(string root, string path)
        {
            List<MediaCatalogueItem> items = LoadOrBuildIndex(root, null, null);
            string folder = string.IsNullOrEmpty(path) || path == root ? string.Empty : (path.EndsWith("/", StringComparison.Ordinal) ? path : path + "/");
            List<MediaCatalogueItem> folders = new List<MediaCatalogueItem>();
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            lock (_lock)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    MediaCatalogueItem it = items[i];
                    if (!it.Path.StartsWith(folder, StringComparison.Ordinal) || it.SingleFile == null)
                    {
                        continue;
                    }
                    string rest = it.Path.Substring(folder.Length);
                    int slash = rest.IndexOf('/');
                    if (slash < 0)
                    {
                        // A disk with several programs is several releases, and one file here.
                        if (seen.Add("\n" + it.Path))
                        {
                            files.Add(it.SingleFile);
                        }
                    }
                    else if (seen.Add(rest.Substring(0, slash)))
                    {
                        string name = rest.Substring(0, slash);
                        folders.Add(new MediaCatalogueItem(Id, root, folder + name + "/", name, string.Empty, 0, string.Empty, null));
                    }
                }
            }
            return new MediaCatalogueFolder(folder, folders.ToArray(), files.ToArray());
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            List<MediaCatalogueItem> items = LoadOrBuildIndex(root, progress, null);
            List<MediaCatalogueItem> hits = new List<MediaCatalogueItem>();
            int limit = query.MaxResults > 0 ? query.MaxResults : int.MaxValue;
            lock (_lock)
            {
                for (int i = 0; i < items.Count && hits.Count < limit; i++)
                {
                    if (FolderIndexProvider.Matches(items[i], query.Words))
                    {
                        hits.Add(items[i]);
                    }
                }
            }
            return hits.ToArray();
        }

        /// <inheritdoc />
        public MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            if (item.SingleFile != null)
            {
                return new MediaCatalogueRelease(item, new[] { item.SingleFile }, Array.Empty<MediaCatalogueFile>());
            }
            MediaCatalogueFolder folder = Browse(item.Root, item.Path);
            return new MediaCatalogueRelease(item, folder.Files, Array.Empty<MediaCatalogueFile>());
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            // No checksums in these lists; the shared step copies and renames.
            ProviderDownload.ToFile(_transport, file, destinationPath, progress);
        }

        /// <inheritdoc />
        public void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            LoadOrBuildIndex(root, progress, partial);
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
            lock (_lock)
            {
                _indexes.Remove(root);
                _checkedAt.Remove(root);
            }
            string path = MediaIndexFile.PathFor(_cacheDirectory, Id, root);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] UntypedItems(string root)
        {
            // Every release is one file, typed by its extension when listed.
            return Array.Empty<MediaCatalogueItem>();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
            // Nothing to record: see UntypedItems.
        }

        /// <inheritdoc />
        /// <remarks>
        /// The lists are read again whole either way: there is no cheaper look at a list than the list.
        /// </remarks>
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            List<MediaCatalogueItem> old = LoadOrBuildIndex(root, progress, null);
            List<MediaCatalogueItem> fresh = BuildFresh(root, progress, null);
            DateTime now = DateTime.UtcNow;
            lock (_lock)
            {
                int changes = FolderIndexProvider.CountDifferences(old, fresh);
                _indexes[root] = fresh;
                _checkedAt[root] = now;
                WriteIndex(root, fresh, now);
                return changes;
            }
        }

        /// <inheritdoc />
        public DateTime? IndexCheckedAtUtc(string root)
        {
            lock (_lock)
            {
                if (_checkedAt.TryGetValue(root, out DateTime when))
                {
                    return when;
                }
            }
            return TryLoad(root, out DateTime loadedAt) != null ? loadedAt : null;
        }

        private static bool LooksLikeHtml(string text)
        {
            string head = text.Length > 4096 ? text.Substring(0, 4096) : text;
            string trimmed = head.TrimStart('﻿', ' ', '\t', '\r', '\n');
            if (trimmed.Length > 0 && trimmed[0] == '<')
            {
                return true;
            }
            return head.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0
                || head.IndexOf("<a ", StringComparison.OrdinalIgnoreCase) >= 0
                || head.IndexOf("<body", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string[] FirstLines(string text, int max)
        {
            List<string> lines = new List<string>(max);
            int at = 0;
            while (at < text.Length && lines.Count < max)
            {
                int end = text.IndexOf('\n', at);
                if (end < 0)
                {
                    end = text.Length;
                }
                string line = text.Substring(at, end - at).TrimEnd('\r');
                if (line.Trim().Length > 0)
                {
                    lines.Add(line);
                }
                at = end + 1;
            }
            return lines.ToArray();
        }

        private static char DetectSeparator(string[] lines)
        {
            char[] candidates = { ';', '\t', '|', ',' };
            char best = ';';
            int bestScore = -1;
            for (int c = 0; c < candidates.Length; c++)
            {
                // The count found on most rows, and on how many rows it is found.
                Dictionary<int, int> rowsWithCount = new Dictionary<int, int>();
                for (int i = 0; i < lines.Length; i++)
                {
                    int n = CountOutsideQuotes(lines[i], candidates[c]);
                    if (n > 0)
                    {
                        rowsWithCount[n] = rowsWithCount.TryGetValue(n, out int k) ? k + 1 : 1;
                    }
                }
                int score = 0;
                Dictionary<int, int>.Enumerator e = rowsWithCount.GetEnumerator();
                while (e.MoveNext())
                {
                    if (e.Current.Value > score)
                    {
                        score = e.Current.Value;
                    }
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidates[c];
                }
            }
            return best;
        }

        private static int CountOutsideQuotes(string line, char c)
        {
            bool quoted = false;
            int n = 0;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '"')
                {
                    quoted = !quoted;
                }
                else if (!quoted && line[i] == c)
                {
                    n++;
                }
            }
            return n;
        }

        private static int DetectPathColumn(List<string[]> rows, string[]? onlyExtensions)
        {
            int best = 0;
            int bestScore = 0;
            for (int col = 0; col < 100; col++)
            {
                int score = 0;
                bool any = false;
                for (int r = 0; r < rows.Count; r++)
                {
                    if (col >= rows[r].Length)
                    {
                        continue;
                    }
                    any = true;
                    string cell = rows[r][col];
                    if (cell.Length > 0 && cell.IndexOf(' ') < 0 && FolderIndexProvider.KeepsExtension(FolderIndexProvider.ExtensionOf(cell), onlyExtensions))
                    {
                        score++;
                    }
                }
                if (!any)
                {
                    break;
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = col + 1;
                }
            }
            return best;
        }

        private static int DetectTitleColumn(List<string[]> rows, int pathColumn)
        {
            int widest = 0;
            for (int r = 0; r < rows.Count; r++)
            {
                widest = Math.Max(widest, rows[r].Length);
            }
            for (int col = 0; col < widest; col++)
            {
                if (col + 1 == pathColumn)
                {
                    continue;
                }
                int filled = 0;
                for (int r = 0; r < rows.Count; r++)
                {
                    if (col < rows[r].Length && HasLetter(rows[r][col]))
                    {
                        filled++;
                    }
                }
                if (filled * 2 > rows.Count)
                {
                    return col + 1;
                }
            }
            return 0;
        }

        private static bool HasLetter(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsLetter(s[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static void ParseLinks(string root, string baseUrl, string pageUrl, string html, string[]? onlyExtensions, List<MediaCatalogueItem> items)
        {
            Uri page = new Uri(pageUrl);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            int at = 0;
            while (true)
            {
                int a = html.IndexOf("<a ", at, StringComparison.OrdinalIgnoreCase);
                if (a < 0)
                {
                    break;
                }
                int tagEnd = html.IndexOf('>', a);
                if (tagEnd < 0)
                {
                    break;
                }
                at = tagEnd;
                string? href = FolderIndexProvider.ReadHref(html, a, tagEnd);
                if (href == null)
                {
                    continue;
                }
                href = WebUtility.HtmlDecode(href).Trim();
                if (href.Length == 0 || href[0] == '#' || href.IndexOf('?') >= 0 || href.IndexOf('#') >= 0
                    || href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!Uri.TryCreate(page, href, out Uri? target) || (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
                {
                    continue;
                }
                string? relative = UnderBase(target, baseUrl);
                if (relative == null || relative.Length == 0 || relative.EndsWith("/", StringComparison.Ordinal)
                    || !FolderIndexProvider.KeepsExtension(FolderIndexProvider.ExtensionOf(relative), onlyExtensions)
                    || !seen.Add(relative))
                {
                    continue;
                }
                items.Add(MakeItem(root, baseUrl, relative, null, null, null));
            }
        }

        private static void ParseCsv(string root, string baseUrl, string text, ListPageSettings s, List<MediaCatalogueItem> items)
        {
            if (s.PathColumn == 0)
            {
                // No column ends in a media extension: nothing on this list is a file.
                return;
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Trim().Length == 0)
                {
                    continue;
                }
                string[] fields = SplitCsvRow(line, s.Separator);
                if (s.PathColumn > fields.Length)
                {
                    continue;
                }
                string path = fields[s.PathColumn - 1].Replace('\\', '/');
                string? url = null;
                if (path.IndexOf("://", StringComparison.Ordinal) >= 0)
                {
                    // A full address: on the base's site it is a path under the base like the
                    // others (the SidecarTridge a.csv has one such row, written with http), else
                    // it is kept as it is.
                    if (!Uri.TryCreate(path, UriKind.Absolute, out Uri? full) || (full.Scheme != Uri.UriSchemeHttp && full.Scheme != Uri.UriSchemeHttps))
                    {
                        continue;
                    }
                    string? under = UnderBase(full, baseUrl);
                    if (under == null)
                    {
                        url = full.AbsoluteUri;
                        path = full.AbsoluteUri;
                    }
                    else
                    {
                        path = under;
                    }
                }
                else
                {
                    path = path.TrimStart('/');
                    if (path.StartsWith("./", StringComparison.Ordinal))
                    {
                        path = path.Substring(2);
                    }
                }
                string? title = s.TitleColumn > 0 && s.TitleColumn <= fields.Length && fields[s.TitleColumn - 1].Length > 0 ? fields[s.TitleColumn - 1] : null;
                // A header row, or a path that climbs out of the base, is not a file. One disk can
                // carry several programs, each on its own row: a release is a row, so the same path
                // under two titles is two releases (eight disks of the real a.csv do this).
                if (path.Length == 0 || (url == null && path.IndexOf("..", StringComparison.Ordinal) >= 0)
                    || !FolderIndexProvider.KeepsExtension(FolderIndexProvider.ExtensionOf(path), s.OnlyExtensions)
                    || !seen.Add(path + "\n" + (title ?? string.Empty)))
                {
                    continue;
                }
                string? group = s.GroupColumn > 0 && s.GroupColumn <= fields.Length && fields[s.GroupColumn - 1].Length > 0 ? fields[s.GroupColumn - 1] : null;
                items.Add(MakeItem(root, baseUrl, path, url, title, group));
            }
        }

        // The decoded path of an address under the base, comparing host, port and path but not
        // the scheme (a list may write http for the site it serves over https); null when it is
        // not under the base.
        private static string? UnderBase(Uri target, string baseUrl)
        {
            Uri b = new Uri(baseUrl);
            if (!string.Equals(target.Host, b.Host, StringComparison.OrdinalIgnoreCase) || (!target.IsDefaultPort && !b.IsDefaultPort && target.Port != b.Port))
            {
                return null;
            }
            string path = target.AbsolutePath;
            if (!path.StartsWith(b.AbsolutePath, StringComparison.Ordinal))
            {
                return null;
            }
            return Uri.UnescapeDataString(path.Substring(b.AbsolutePath.Length));
        }

        // One release: the title from the list when it gives one, else from the file name; the
        // group, when the list has one, as the publisher. The download is the base plus the
        // path, unless the list gave a full address on another site.
        private static MediaCatalogueItem MakeItem(string root, string baseUrl, string relativePath, string? url, string? title, string? group)
        {
            string name = MediaIndexFile.LastSegment(relativePath);
            MediaCatalogueFile file = new MediaCatalogueFile(Id, relativePath, name, -1, null, url ?? baseUrl + FolderIndexProvider.EncodePath(relativePath));
            bool gzip = file.Extension == MediaArchiveExtractor.GzipExtension;
            MediaFileNameParser.ParsedName parsed = title != null
                ? MediaFileNameParser.Parse(title, stripExtension: false)
                : MediaFileNameParser.Parse(gzip ? MediaArchiveExtractor.GzipMemberName(name) : name, stripExtension: true);
            string publisher = group ?? parsed.Publisher;
            return new MediaCatalogueItem(Id, root, relativePath, parsed.Title, publisher, parsed.Year, parsed.Flags, file, new[] { MediaArchiveExtractor.MediaExtensionOf(name) });
        }

        private ListPageSettings SettingsFor(string root)
        {
            lock (_lock)
            {
                return _settings.TryGetValue(root, out ListPageSettings? s) ? s : new ListPageSettings();
            }
        }

        private List<MediaCatalogueItem> LoadOrBuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            lock (_lock)
            {
                if (_indexes.TryGetValue(root, out List<MediaCatalogueItem>? cached))
                {
                    return cached;
                }
            }
            List<MediaCatalogueItem>? loaded = TryLoad(root, out DateTime loadedAt);
            if (loaded != null)
            {
                lock (_lock)
                {
                    _indexes[root] = loaded;
                    _checkedAt[root] = loadedAt;
                }
                partial?.Invoke(loaded.ToArray());
                return loaded;
            }
            List<MediaCatalogueItem> fresh = BuildFresh(root, progress, partial);
            DateTime now = DateTime.UtcNow;
            lock (_lock)
            {
                _indexes[root] = fresh;
                _checkedAt[root] = now;
                WriteIndex(root, fresh, now);
            }
            return fresh;
        }

        // Reads the root and every further list, the layout found once from the root and used for all.
        private List<MediaCatalogueItem> BuildFresh(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            ListPageSettings declared = SettingsFor(root);
            int total = 1 + declared.MorePages.Length;
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            progress?.Invoke("Reading the list", 0, total);
            string text = _transport.GetText(root);
            MediaCatalogueItem[] first = Parse(root, root, text, declared, out ListPageSettings used);
            AddNew(items, seen, first);
            progress?.Invoke("List read", 1, total);
            partial?.Invoke(items.ToArray());
            Uri rootUri = new Uri(root);
            for (int i = 0; i < declared.MorePages.Length; i++)
            {
                Thread.Sleep(declared.Pause ?? PagePause);
                string url = new Uri(rootUri, declared.MorePages[i]).AbsoluteUri;
                progress?.Invoke("Reading " + declared.MorePages[i], i + 1, total);
                string more = _transport.GetText(url);
                AddNew(items, seen, Parse(root, url, more, used, out _));
                partial?.Invoke(items.ToArray());
            }
            progress?.Invoke("Lists read", total, total);
            return items;
        }

        private static void AddNew(List<MediaCatalogueItem> items, HashSet<string> seen, MediaCatalogueItem[] found)
        {
            for (int i = 0; i < found.Length; i++)
            {
                if (seen.Add(found[i].Path + "\n" + found[i].Title))
                {
                    items.Add(found[i]);
                }
            }
        }

        private List<MediaCatalogueItem>? TryLoad(string root, out DateTime checkedAt)
        {
            checkedAt = default;
            string path = MediaIndexFile.PathFor(_cacheDirectory, Id, root);
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
                JsonElement top = doc.RootElement;
                if (!MediaIndexFile.TryReadCheckedAt(top, out checkedAt)
                    || !top.TryGetProperty("items", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }
                string baseUrl = BaseFor(root, SettingsFor(root));
                List<MediaCatalogueItem> items = new List<MediaCatalogueItem>(arr.GetArrayLength());
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    items.Add(MediaIndexFile.ReadItem(e.Current, Id, root, p => baseUrl + FolderIndexProvider.EncodePath(p)));
                }
                return items;
            }
            catch (JsonException)
            {
                // A damaged index is read again from the site.
                return null;
            }
        }

        private void WriteIndex(string root, List<MediaCatalogueItem> items, DateTime checkedAt)
        {
            string path = MediaIndexFile.PathFor(_cacheDirectory, Id, root);
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            using FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
            w.WriteStartObject();
            w.WriteString("site", Id);
            w.WriteString("root", root);
            w.WriteString("checkedAtUtc", checkedAt.ToString("o", CultureInfo.InvariantCulture));
            w.WriteStartArray("items");
            for (int i = 0; i < items.Count; i++)
            {
                MediaIndexFile.WriteItem(w, items[i]);
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
    }
}
