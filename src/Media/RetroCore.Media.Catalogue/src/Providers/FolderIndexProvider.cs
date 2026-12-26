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
using System.Threading;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// A folder of files on a plain web server, read from its folder pages: the Color Computer
    /// Archive, the Asimov Apple II mirror, djupdal.org for the Tiki-100, bitsavers and VTDA for
    /// the Suns, pigwa.net for the Atari ST, ibiblio for FreeDOS.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The root is the folder's URL, ending in a slash. A folder page is whatever the server
    /// makes of it (Apache, a Bootstrap table, a hand-written list); what they share is one
    /// relative link per entry, ending in a slash for a folder. Measured 2026-10-31 on six
    /// sites: a link with no scheme, no leading slash and no query is an entry, everything else
    /// (sort links, the parent, the site's own pages) is not. A size is read when the row gives
    /// one: exact bytes from <c>title="N bytes"</c> (the Asimov mirror), else the rounded Apache
    /// cell (<c>41K</c>, <c>12M</c>), which is written down as that many KiB or MiB.
    /// </para>
    /// <para>
    /// The index is built in one of two ways. With the <c>index</c> parameter, a text file that
    /// lists every path on the site (<c>site_files.txt</c> on the Asimov mirror, one path per
    /// line as <c>./images/games/x.dsk</c>; <c>IndexByDate.txt</c> on bitsavers, <c>date time
    /// path</c>) is read once and the lines under the root are kept: one request for 16 000
    /// disk images. Without it the folders under the root are walked breadth-first, at most
    /// <see cref="MaxWalkFolders"/> of them, one request each; <c>walk=no</c> forbids the walk
    /// (VTDA asks for 60 seconds between requests), and then only browsing works. The index is
    /// cached on disk and checked for changes on request, like World of Dragon's.
    /// </para>
    /// <para>
    /// Each file is a release of its own, typed by its extension and titled by its name through
    /// <see cref="MediaFileNameParser"/> (TOSEC-style names carry the year and publisher).
    /// Text, documents and pictures are left out. No checksums: these servers give none.
    /// </para>
    /// <para>
    /// A walk waits <see cref="DefaultWalkPause"/> between two folder pages, or the seconds a
    /// site's <c>pause</c> parameter names (a robots.txt <c>Crawl-delay</c>, say), so a walk of
    /// 300 folders on a small private site is a few minutes of polite reading, not a burst.
    /// </para>
    /// <para>
    /// Parameters: <c>index</c> (URL of the text index), <c>walk</c> (<c>no</c> forbids
    /// walking), <c>extensions</c> (a comma list; only these are kept), <c>pause</c> (seconds
    /// between two walk requests). Anything else is refused.
    /// </para>
    /// </remarks>
    public sealed class FolderIndexProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>; the root is the folder URL.
        /// </summary>
        public const string Id = "folderindex";

        /// <summary>
        /// The most folders a walk visits under one root.
        /// </summary>
        public const int MaxWalkFolders = 300;

        /// <summary>
        /// The wait between two folder pages of a walk when the site names none: one second.
        /// </summary>
        public static readonly TimeSpan DefaultWalkPause = TimeSpan.FromSeconds(1);

        /// <summary>
        /// How long a text index read for one root is used again for another root that names the
        /// same index URL: ten minutes.
        /// </summary>
        /// <remarks>
        /// The Asimov mirror's <c>site_files.txt</c> (2.5 MB) lists every branch, and the Apple II
        /// models have one root per branch (games, masters, educational, ...). Without this, a
        /// pack build or a first search read the same file once per branch. Ten minutes covers
        /// one build of every root and is short enough that an update check still reads the site.
        /// </remarks>
        public static readonly TimeSpan SharedIndexLifetime = TimeSpan.FromMinutes(10);

        /// <summary>
        /// The parameter naming the site's text index.
        /// </summary>
        public const string IndexParameter = "index";

        /// <summary>
        /// The parameter giving the seconds between two walk requests.
        /// </summary>
        public const string PauseParameter = "pause";

        /// <summary>
        /// The parameter that forbids walking the folders (<c>no</c>).
        /// </summary>
        public const string WalkParameter = "walk";

        /// <summary>
        /// The parameter listing the only extensions to keep, comma separated.
        /// </summary>
        public const string ExtensionsParameter = "extensions";

        /// <summary>
        /// Extensions that are never media: documents, pictures, pages, sounds, checksums.
        /// </summary>
        private static readonly string[] s_skipExtensions =
        {
            "txt", "nfo", "diz", "doc", "docx", "pdf", "html", "htm", "md", "xml", "json", "csv",
            "jpg", "jpeg", "png", "gif", "bmp", "wav", "mp3", "ogg", "mid", "md5", "sha1", "sha256", "sig", "asc", "msg",
        };

        private readonly object _lock = new object();

        private readonly Dictionary<string, IndexState> _indexes = new Dictionary<string, IndexState>(StringComparer.Ordinal);

        private readonly Dictionary<string, Settings> _settings = new Dictionary<string, Settings>(StringComparer.Ordinal);

        private readonly Dictionary<string, SharedIndexText> _indexTexts = new Dictionary<string, SharedIndexText>(StringComparer.Ordinal);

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
        public FolderIndexProvider(IMediaCatalogueTransport transport, string cacheDirectory)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _cacheDirectory = cacheDirectory ?? throw new ArgumentNullException(nameof(cacheDirectory));
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "Folder index";

        /// <inheritdoc />
        /// <remarks>
        /// A shape, not one site: there is no one page to open. The root itself is the page.
        /// </remarks>
        public string HomePage => string.Empty;

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities =>
            MediaCatalogueCapabilities.Browse | MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Indexed;

        /// <summary>
        /// The wait between two folder pages of a walk for a root with no <c>pause</c> parameter.
        /// Tests set zero.
        /// </summary>
        public TimeSpan WalkPause { get; set; } = DefaultWalkPause;

        /// <inheritdoc />
        public void UseParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }
            Settings s = new Settings();
            IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
            while (e.MoveNext())
            {
                string name = e.Current.Key;
                string value = e.Current.Value;
                if (string.Equals(name, IndexParameter, StringComparison.OrdinalIgnoreCase))
                {
                    s.IndexUrl = value;
                }
                else if (string.Equals(name, WalkParameter, StringComparison.OrdinalIgnoreCase))
                {
                    s.WalkAllowed = !string.Equals(value, "no", StringComparison.OrdinalIgnoreCase);
                }
                else if (string.Equals(name, ExtensionsParameter, StringComparison.OrdinalIgnoreCase))
                {
                    s.OnlyExtensions = SplitExtensions(value);
                }
                else if (string.Equals(name, PauseParameter, StringComparison.OrdinalIgnoreCase))
                {
                    if (!double.TryParse(value, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out double seconds) || seconds > 600)
                    {
                        throw new ArgumentException(DisplayName + " pause is seconds between 0 and 600; \"" + value + "\" is not (root " + root + ").", nameof(parameters));
                    }
                    s.Pause = TimeSpan.FromSeconds(seconds);
                }
                else
                {
                    throw new ArgumentException(DisplayName + " does not take \"" + name + "\"; it takes " + IndexParameter + ", " + WalkParameter + ", " + ExtensionsParameter + " and " + PauseParameter + " (root " + root + ").", nameof(parameters));
                }
            }
            lock (_lock)
            {
                _settings[root] = s;
            }
        }

        /// <inheritdoc />
        public MediaCatalogueFolder Browse(string root, string path)
        {
            string folder = NormalizeFolderPath(root, path);
            string html = _transport.GetText(FolderUrl(root, folder));
            return ParseFolderPage(root, folder, html, SettingsFor(root).OnlyExtensions);
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            IndexState state = LoadOrBuildIndex(root, progress, null);
            List<MediaCatalogueItem> hits = new List<MediaCatalogueItem>();
            int limit = query.MaxResults > 0 ? query.MaxResults : int.MaxValue;
            lock (_lock)
            {
                for (int i = 0; i < state.Items.Count && hits.Count < limit; i++)
                {
                    if (Matches(state.Items[i], query.Words))
                    {
                        hits.Add(state.Items[i]);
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
            // A folder release: its files are the folder's files.
            MediaCatalogueFolder folder = Browse(item.Root, item.Path);
            return new MediaCatalogueRelease(item, folder.Files, Array.Empty<MediaCatalogueFile>());
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            // No checksum on these servers; the shared step copies and renames.
            ProviderDownload.ToFile(_transport, file, destinationPath, progress);
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
            lock (_lock)
            {
                _indexes.Remove(root);
            }
            string path = MediaIndexFile.PathFor(_cacheDirectory, Id, root);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        /// <inheritdoc />
        public void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            LoadOrBuildIndex(root, progress, partial);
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
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            IndexState old = LoadOrBuildIndex(root, progress, null);
            IndexState fresh = BuildFresh(root, progress, null, deep ? int.MaxValue : 1);
            int changes;
            lock (_lock)
            {
                changes = deep ? CountDifferences(old.Items, fresh.Items) : CountDifferences(TopLevelOnly(root, old.Items), fresh.Items);
                if (deep)
                {
                    _indexes[root] = fresh;
                    WriteIndex(root, fresh);
                }
                else
                {
                    old.CheckedAtUtc = DateTime.UtcNow;
                    WriteIndex(root, old);
                }
            }
            return changes;
        }

        /// <inheritdoc />
        public DateTime? IndexCheckedAtUtc(string root)
        {
            lock (_lock)
            {
                if (_indexes.TryGetValue(root, out IndexState? state))
                {
                    return state.CheckedAtUtc;
                }
            }
            IndexState? loaded = TryLoad(root);
            return loaded?.CheckedAtUtc;
        }

        /// <summary>
        /// The URL of a folder under a root.
        /// </summary>
        /// <param name="root">
        /// The root URL, ending in a slash.
        /// </param>
        /// <param name="folder">
        /// The folder path under the root, empty for the root, else ending in a slash, with
        /// each segment URL-encoded as the page linked it.
        /// </param>
        /// <returns>
        /// The absolute URL.
        /// </returns>
        public static string FolderUrl(string root, string folder)
        {
            return root + folder;
        }

        /// <summary>
        /// Reads a folder page: every relative link is an entry, a folder when it ends in a
        /// slash. Sort links, the parent link and absolute links are not entries.
        /// </summary>
        /// <param name="root">
        /// The root URL.
        /// </param>
        /// <param name="folder">
        /// The folder path under the root the page shows (empty for the root).
        /// </param>
        /// <param name="html">
        /// The page.
        /// </param>
        /// <param name="onlyExtensions">
        /// When not null, the only file extensions kept.
        /// </param>
        /// <returns>
        /// The folders and files, in page order; files that are not media are left out.
        /// </returns>
        public static MediaCatalogueFolder ParseFolderPage(string root, string folder, string html, string[]? onlyExtensions)
        {
            if (html == null)
            {
                throw new ArgumentNullException(nameof(html));
            }
            List<MediaCatalogueItem> folders = new List<MediaCatalogueItem>();
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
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
                string? href = ReadHref(html, a, tagEnd);
                if (href == null || !IsEntryLink(href) || !seen.Add(href))
                {
                    continue;
                }
                string decoded = Uri.UnescapeDataString(href);
                if (href.EndsWith("/", StringComparison.Ordinal))
                {
                    string name = decoded.Substring(0, decoded.Length - 1);
                    string path = folder + href;
                    folders.Add(new MediaCatalogueItem(Id, root, path, name, string.Empty, 0, string.Empty, null));
                    continue;
                }
                string extension = ExtensionOf(decoded);
                if (!KeepsExtension(extension, onlyExtensions))
                {
                    continue;
                }
                long size = ReadSizeInRow(html, tagEnd);
                files.Add(new MediaCatalogueFile(Id, folder + href, decoded, size, null, root + folder + href));
            }
            return new MediaCatalogueFolder(folder, folders.ToArray(), files.ToArray());
        }

        /// <summary>
        /// Reads a site's text index, and keeps the files under the root.
        /// </summary>
        /// <remarks>
        /// Two layouts, told apart by the text itself:
        ///  - a list of paths, one per line, with bitsavers' <c>date time</c> in front allowed
        ///    (Asimov's <c>site_files.txt</c>, bitsavers' <c>IndexByDate.txt</c>). These have no
        ///    line ending in a slash.
        ///  - a tree: a line ending in a slash names a folder by its full path, and the bare names
        ///    after it are the files in that folder. Lines starting with a dash describe the file
        ///    above, lines starting with a star describe the folder, and a line holding
        ///    <c>@ -></c> is a link to another folder; none of those are files. This is the
        ///    <c>ALLFILES</c> index of the zimmers Commodore tree and its mirrors.
        /// A tree's descriptions are not kept: a release has no place for them yet.
        /// </remarks>
        /// <param name="root">
        /// The root URL.
        /// </param>
        /// <param name="indexUrl">
        /// The index file's URL; its folder is what the lines are relative to.
        /// </param>
        /// <param name="text">
        /// The index.
        /// </param>
        /// <param name="onlyExtensions">
        /// When not null, the only file extensions kept.
        /// </param>
        /// <returns>
        /// One release per media file under the root.
        /// </returns>
        public static MediaCatalogueItem[] ParseTextIndex(string root, string indexUrl, string text, string[]? onlyExtensions)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }
            string indexBase = indexUrl.Substring(0, indexUrl.LastIndexOf('/') + 1);
            if (!root.StartsWith(indexBase, StringComparison.Ordinal))
            {
                throw new ArgumentException("The index " + indexUrl + " lists paths under " + indexBase + ", which the root " + root + " is not under.", nameof(indexUrl));
            }
            string under = root.Substring(indexBase.Length);
            string underDecoded = Uri.UnescapeDataString(under);
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            string[] lines = text.Split('\n');
            // Set by a folder line; null while the index is a plain list of paths.
            string? folder = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r').Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                line = StripDateTime(line);
                if (line.StartsWith("./", StringComparison.Ordinal))
                {
                    line = line.Substring(2);
                }
                if (line.EndsWith("/", StringComparison.Ordinal))
                {
                    folder = line;
                    continue;
                }
                if (folder != null)
                {
                    if (IsTreeNoteLine(line))
                    {
                        continue;
                    }
                    if (line.IndexOf('/') < 0)
                    {
                        line = folder + line;
                    }
                }
                if (!line.StartsWith(underDecoded, StringComparison.Ordinal))
                {
                    continue;
                }
                string relative = line.Substring(underDecoded.Length);
                string extension = ExtensionOf(relative);
                if (!KeepsExtension(extension, onlyExtensions))
                {
                    continue;
                }
                items.Add(MakeFileItem(root, relative, -1));
            }
            return items.ToArray();
        }

        /// <summary>
        /// The release for one file under a root: its name parsed for the title, year and
        /// publisher, typed by its extension, downloaded from the root plus its encoded path.
        /// </summary>
        /// <param name="root">
        /// The root URL.
        /// </param>
        /// <param name="relativePath">
        /// The decoded path under the root.
        /// </param>
        /// <param name="sizeBytes">
        /// The size, or -1 when unknown.
        /// </param>
        /// <returns>
        /// The release.
        /// </returns>
        public static MediaCatalogueItem MakeFileItem(string root, string relativePath, long sizeBytes)
        {
            string name = MediaIndexFile.LastSegment(relativePath);
            MediaCatalogueFile file = new MediaCatalogueFile(Id, relativePath, name, sizeBytes, null, root + EncodePath(relativePath));
            // A gzip is typed by the file inside it ("Game.d64.gz" is a d64), and titled without
            // either extension; it is unpacked after the download (MediaArchiveExtractor).
            bool gzip = file.Extension == MediaArchiveExtractor.GzipExtension;
            MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(gzip ? MediaArchiveExtractor.GzipMemberName(name) : name, stripExtension: true);
            return new MediaCatalogueItem(Id, root, relativePath, parsed.Title, parsed.Publisher, parsed.Year, parsed.Flags, file, new[] { MediaArchiveExtractor.MediaExtensionOf(name) });
        }

        /// <summary>
        /// Encodes each segment of a path for a URL, keeping the slashes.
        /// </summary>
        /// <param name="path">
        /// The decoded path.
        /// </param>
        /// <returns>
        /// The encoded path.
        /// </returns>
        public static string EncodePath(string path)
        {
            string[] parts = path.Split('/');
            StringBuilder sb = new StringBuilder(path.Length + 16);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    sb.Append('/');
                }
                sb.Append(Uri.EscapeDataString(parts[i]));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Reads a rounded Apache size such as <c>41K</c>, <c>12M</c>, <c>1.5G</c> or <c>512</c>.
        /// </summary>
        /// <param name="text">
        /// The cell text, trimmed.
        /// </param>
        /// <returns>
        /// The bytes, or -1 when the text is not a size (<c>-</c> for a folder).
        /// </returns>
        public static long ParseRoundedSize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return -1;
            }
            char last = text[text.Length - 1];
            long unit = 1;
            string number = text;
            if (last == 'K' || last == 'M' || last == 'G')
            {
                unit = last == 'K' ? 1024L : last == 'M' ? 1024L * 1024 : 1024L * 1024 * 1024;
                number = text.Substring(0, text.Length - 1);
            }
            if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value))
            {
                return -1;
            }
            return (long)(value * unit);
        }

        private static bool IsEntryLink(string href)
        {
            if (href.Length == 0 || href[0] == '/' || href[0] == '?' || href[0] == '#' || href[0] == '.')
            {
                return false;
            }
            return href.IndexOf("://", StringComparison.Ordinal) < 0 && href.IndexOf('?') < 0 && href.IndexOf('#') < 0 && !href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);
        }

        internal static string? ReadHref(string html, int tagStart, int tagEnd)
        {
            int h = html.IndexOf("href=", tagStart, tagEnd - tagStart, StringComparison.OrdinalIgnoreCase);
            if (h < 0)
            {
                return null;
            }
            int q = h + 5;
            if (q >= tagEnd)
            {
                return null;
            }
            char quote = html[q];
            if (quote != '"' && quote != '\'')
            {
                return null;
            }
            int end = html.IndexOf(quote, q + 1);
            return end < 0 || end > tagEnd ? null : html.Substring(q + 1, end - q - 1);
        }

        /// <summary>
        /// The size given in the rest of the link's table row: exact bytes from a
        /// <c>title="N bytes"</c>, else the first right-aligned Apache size cell.
        /// </summary>
        private static long ReadSizeInRow(string html, int from)
        {
            int rowEnd = html.IndexOf("</tr>", from, StringComparison.OrdinalIgnoreCase);
            if (rowEnd < 0)
            {
                return -1;
            }
            int bytes = html.IndexOf(" bytes\"", from, rowEnd - from, StringComparison.Ordinal);
            if (bytes >= 0)
            {
                int start = bytes;
                while (start > from && char.IsDigit(html[start - 1]))
                {
                    start--;
                }
                if (start < bytes && long.TryParse(html.AsSpan(start, bytes - start), NumberStyles.None, CultureInfo.InvariantCulture, out long exact))
                {
                    return exact;
                }
            }
            int cell = html.IndexOf("align=\"right\">", from, rowEnd - from, StringComparison.OrdinalIgnoreCase);
            while (cell >= 0)
            {
                int textStart = cell + 14;
                int textEnd = html.IndexOf('<', textStart);
                if (textEnd < 0 || textEnd > rowEnd)
                {
                    break;
                }
                long size = ParseRoundedSize(html.Substring(textStart, textEnd - textStart).Trim());
                if (size >= 0)
                {
                    return size;
                }
                cell = html.IndexOf("align=\"right\">", textEnd, rowEnd - textEnd, StringComparison.OrdinalIgnoreCase);
            }
            return -1;
        }

        // In a tree index (see ParseTextIndex): "- text" describes the file above, "* text" the
        // folder, a lone dash or star continues one, and "name@ -> target" is a link to a folder.
        private static bool IsTreeNoteLine(string line)
        {
            if (line == "-" || line == "*" || line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                return true;
            }
            return line.IndexOf("@ -> ", StringComparison.Ordinal) >= 0;
        }

        private static string StripDateTime(string line)
        {
            // bitsavers: "2026-10-10 15:12:17 path"
            if (line.Length > 20 && line[4] == '-' && line[7] == '-' && line[10] == ' ' && line[13] == ':' && line[16] == ':' && line[19] == ' ')
            {
                return line.Substring(20).TrimStart();
            }
            return line;
        }

        // The extension that says what the file is: for "Game.d64.gz" that is "d64", the file
        // inside the gzip, so the extension filter and the skip list see the media, not the packing.
        internal static string ExtensionOf(string name)
        {
            int slash = name.LastIndexOf('/');
            return MediaArchiveExtractor.MediaExtensionOf(slash < 0 ? name : name.Substring(slash + 1));
        }

        internal static bool KeepsExtension(string extension, string[]? onlyExtensions)
        {
            if (extension.Length == 0)
            {
                return false;
            }
            if (onlyExtensions != null)
            {
                for (int i = 0; i < onlyExtensions.Length; i++)
                {
                    if (onlyExtensions[i] == extension)
                    {
                        return true;
                    }
                }
                return false;
            }
            for (int i = 0; i < s_skipExtensions.Length; i++)
            {
                if (s_skipExtensions[i] == extension)
                {
                    return false;
                }
            }
            return true;
        }

        private static string[]? SplitExtensions(string value)
        {
            string[] parts = value.Split(',');
            List<string> list = new List<string>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim().TrimStart('.').ToLowerInvariant();
                if (p.Length > 0)
                {
                    list.Add(p);
                }
            }
            return list.Count == 0 ? null : list.ToArray();
        }

        private static string NormalizeFolderPath(string root, string path)
        {
            if (string.IsNullOrEmpty(path) || path == root)
            {
                return string.Empty;
            }
            if (path.StartsWith(root, StringComparison.Ordinal))
            {
                path = path.Substring(root.Length);
            }
            return path.EndsWith("/", StringComparison.Ordinal) ? path : path + "/";
        }

        internal static bool Matches(MediaCatalogueItem item, string[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (item.Title.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0
                    && item.Publisher.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0
                    && item.Path.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        internal static int CountDifferences(List<MediaCatalogueItem> old, List<MediaCatalogueItem> fresh)
        {
            HashSet<string> oldPaths = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < old.Count; i++)
            {
                oldPaths.Add(old[i].Path);
            }
            HashSet<string> freshPaths = new HashSet<string>(StringComparer.Ordinal);
            int changes = 0;
            for (int i = 0; i < fresh.Count; i++)
            {
                freshPaths.Add(fresh[i].Path);
                if (!oldPaths.Contains(fresh[i].Path))
                {
                    changes++;
                }
            }
            for (int i = 0; i < old.Count; i++)
            {
                if (!freshPaths.Contains(old[i].Path))
                {
                    changes++;
                }
            }
            return changes;
        }

        private static List<MediaCatalogueItem> TopLevelOnly(string root, List<MediaCatalogueItem> items)
        {
            List<MediaCatalogueItem> top = new List<MediaCatalogueItem>();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Path.IndexOf('/') < 0)
                {
                    top.Add(items[i]);
                }
            }
            return top;
        }

        private Settings SettingsFor(string root)
        {
            lock (_lock)
            {
                return _settings.TryGetValue(root, out Settings? s) ? s : new Settings();
            }
        }

        private IndexState LoadOrBuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            lock (_lock)
            {
                if (_indexes.TryGetValue(root, out IndexState? cached))
                {
                    return cached;
                }
            }
            IndexState? loaded = TryLoad(root);
            if (loaded != null)
            {
                lock (_lock)
                {
                    _indexes[root] = loaded;
                }
                partial?.Invoke(loaded.Items.ToArray());
                return loaded;
            }
            IndexState fresh = BuildFresh(root, progress, partial, int.MaxValue);
            lock (_lock)
            {
                _indexes[root] = fresh;
                WriteIndex(root, fresh);
            }
            return fresh;
        }

        /// <summary>
        /// Builds the index from the site: the text index when one is declared, else a walk of
        /// at most <paramref name="maxFolders"/> folders (1 for a shallow check of the root).
        /// </summary>
        private IndexState BuildFresh(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial, int maxFolders)
        {
            Settings s = SettingsFor(root);
            IndexState state = new IndexState { CheckedAtUtc = DateTime.UtcNow };
            if (!string.IsNullOrEmpty(s.IndexUrl))
            {
                progress?.Invoke("Reading the site index", 0, 0);
                string text = ReadIndexText(s.IndexUrl);
                state.Items.AddRange(ParseTextIndex(root, s.IndexUrl, text, s.OnlyExtensions));
                progress?.Invoke("Index read", state.Items.Count, state.Items.Count);
                partial?.Invoke(state.Items.ToArray());
                return state;
            }
            int limit = maxFolders == int.MaxValue ? MaxWalkFolders : maxFolders;
            if (!s.WalkAllowed && limit > 1)
            {
                // The site asked not to be walked; only its root is read, and browsing does the rest.
                limit = 1;
            }
            Queue<string> pending = new Queue<string>();
            pending.Enqueue(string.Empty);
            int visited = 0;
            while (pending.Count > 0 && visited < limit)
            {
                string folder = pending.Dequeue();
                if (visited > 0)
                {
                    Thread.Sleep(s.Pause ?? WalkPause);
                }
                visited++;
                progress?.Invoke("Listing " + (folder.Length == 0 ? "the root" : Uri.UnescapeDataString(folder)), visited, visited + pending.Count);
                string html = _transport.GetText(FolderUrl(root, folder));
                MediaCatalogueFolder page = ParseFolderPage(root, folder, html, s.OnlyExtensions);
                for (int i = 0; i < page.Files.Length; i++)
                {
                    MediaCatalogueFile f = page.Files[i];
                    state.Items.Add(MakeFileItem(root, Uri.UnescapeDataString(f.Path), f.SizeBytes));
                }
                for (int i = 0; i < page.Folders.Length; i++)
                {
                    pending.Enqueue(page.Folders[i].Path);
                }
                partial?.Invoke(state.Items.ToArray());
            }
            return state;
        }

        /// <summary>
        /// The text of a site's index file: from the site, or the copy another root read less than
        /// <see cref="SharedIndexLifetime"/> ago.
        /// </summary>
        private string ReadIndexText(string indexUrl)
        {
            DateTime now = DateTime.UtcNow;
            lock (_lock)
            {
                if (_indexTexts.TryGetValue(indexUrl, out SharedIndexText? shared) && now - shared.ReadAtUtc < SharedIndexLifetime)
                {
                    return shared.Text;
                }
            }
            string text = _transport.GetText(indexUrl);
            lock (_lock)
            {
                _indexTexts[indexUrl] = new SharedIndexText(text, now);
            }
            return text;
        }

        private IndexState? TryLoad(string root)
        {
            string path = MediaIndexFile.PathFor(_cacheDirectory, Id, root);
            if (!File.Exists(path))
            {
                return null;
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
                JsonElement top = doc.RootElement;
                if (!MediaIndexFile.TryReadCheckedAt(top, out DateTime when)
                    || !top.TryGetProperty("items", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }
                IndexState state = new IndexState { CheckedAtUtc = when };
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    state.Items.Add(MediaIndexFile.ReadItem(e.Current, Id, root, p => root + EncodePath(p)));
                }
                return state;
            }
            catch (JsonException)
            {
                // A damaged index is rebuilt from the site.
                return null;
            }
        }

        private void WriteIndex(string root, IndexState state)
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
            w.WriteString("checkedAtUtc", state.CheckedAtUtc.ToString("o", CultureInfo.InvariantCulture));
            w.WriteStartArray("items");
            for (int i = 0; i < state.Items.Count; i++)
            {
                MediaIndexFile.WriteItem(w, state.Items[i]);
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>
        /// The declared values for one root.
        /// </summary>
        private sealed class Settings
        {
            public string? IndexUrl;

            public bool WalkAllowed = true;

            public string[]? OnlyExtensions;

            public TimeSpan? Pause;
        }

        /// <summary>
        /// One root's index in memory.
        /// </summary>
        /// <summary>
        /// One index file's text and when it was read.
        /// </summary>
        private sealed class SharedIndexText
        {
            public SharedIndexText(string text, DateTime readAtUtc)
            {
                Text = text;
                ReadAtUtc = readAtUtc;
            }

            public string Text { get; }

            public DateTime ReadAtUtc { get; }
        }

        private sealed class IndexState
        {
            public readonly List<MediaCatalogueItem> Items = new List<MediaCatalogueItem>();

            public DateTime CheckedAtUtc;
        }
    }
}
