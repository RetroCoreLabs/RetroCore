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
using System.Text.Json;
using System.Threading;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// Demozoo, the demo scene database: productions by platform and kind, each with its
    /// authors, date, screenshots and download links on other hosts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Measured 2026-10-31. The API is <c>https://demozoo.org/api/v1/</c>, JSON. The list
    /// <c>productions/?platform=3&amp;production_type=1&amp;supertype=production</c> answers
    /// <c>count</c>, <c>next</c> (the next page's URL, null on the last), <c>previous</c> and
    /// <c>results[]</c> of 100: <c>id</c>, <c>title</c>, <c>author_nicks[].name</c>,
    /// <c>release_date</c> (<c>yyyy-mm-dd</c>, or a year, or empty), <c>platforms[]</c>,
    /// <c>types[]</c>. C64 (platform 3) demos (type 1) were 15 950. There is no word search:
    /// <c>title=</c> matches a whole title only, so the list is read once into an index that is
    /// searched here. The detail <c>productions/{id}/</c> adds <c>download_links[]</c>
    /// (<c>link_class</c>, <c>url</c>) and <c>screenshots[]</c> (<c>thumbnail_url</c>,
    /// <c>standard_url</c>, <c>original_url</c>). An unknown filter name is silently ignored by
    /// the site, so the root is checked here: only <c>platform</c> and <c>production_type</c>,
    /// both numbers. Platform ids: C64 3, C128 55, VIC-20 21, Atari ST/E 9, ZX Spectrum 2,
    /// BBC Micro 66, Apple II 67. Type ids: Demo 1, Intro 4, Cracktro 13, Musicdisk 7, Diskmag 5,
    /// Game 33.
    /// </para>
    /// <para>
    /// <b>The key.</b> Demozoo's source (<c>api/permissions.py</c>, read 2026-10-31) guards
    /// every generic API view with <c>IsAuthenticatedOrHasAPIKey</c>, and its key parser takes
    /// the key from <c>?api_key=</c> as well as the <c>Authorization: Api-Key</c> header; the
    /// site announced the requirement from 1 November 2026. A user makes a key under their
    /// account (<c>/account/api_keys/</c>, SceneID login) and gives it to RetroCore in one of
    /// three ways: <c>--demozoo-key</c> on the command line (this run), <c>demozoo-key=</c> in
    /// the app's <c>preferences.txt</c> (every run), both handed over with
    /// <see cref="MediaCatalogueRegistry.SetHostSiteParameter"/>; or <c>apikey</c> in the
    /// <c>params</c> of a Demozoo entry in online-sources.json (an entry with the same site and
    /// root as a shipped one adds its params to it, and wins over the other two). One key serves
    /// every Demozoo root. It is sent in the query string. No key is shipped. Without one the
    /// requests go out as they are, and a refusal is reported with what to do.
    /// </para>
    /// <para>
    /// The files live elsewhere: scene.org (its <c>/view/</c> page URL becomes <c>/get/</c> for
    /// the bytes), personal hosts, and CSDb, whose robots rules forbid its download paths, so
    /// those links are not used. Nearly every download is a zip; the type inside is known only
    /// after the download, so a release stays untyped until it is opened, and nothing is typed
    /// in the background (that would be one request per production). Its robots.txt asks for
    /// 10 seconds between page fetches outside the API; the index pages are API calls and are
    /// read with <see cref="PagePause"/> between them.
    /// </para>
    /// <para>
    /// Parameters: <c>apikey</c>. The root is the query, for example
    /// <c>platform=3&amp;production_type=1</c>.
    /// </para>
    /// </remarks>
    public sealed class DemozooProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>; the root is a platform and type query.
        /// </summary>
        public const string Id = "demozoo";

        /// <summary>
        /// The parameter carrying the user's API key.
        /// </summary>
        public const string ApiKeyParameter = "apikey";

        private const string ApiBase = "https://demozoo.org/api/v1/";

        private const string ListUrl = ApiBase + "productions/?supertype=production&format=json&";

        private const string DetailUrl = ApiBase + "productions/";

        private readonly object _lock = new object();

        private readonly Dictionary<string, IndexState> _indexes = new Dictionary<string, IndexState>(StringComparer.Ordinal);

        private readonly Dictionary<string, string> _keys = new Dictionary<string, string>(StringComparer.Ordinal);

        // The last key given for any root: a key belongs to the user's Demozoo account, not to one
        // list, so a key set on one entry serves the others too.
        private string? _siteKey;

        private readonly IMediaCatalogueTransport _transport;

        private readonly string _cacheDirectory;

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="transport">
        /// The HTTP seam.
        /// </param>
        /// <param name="cacheDirectory">
        /// Where the indexes are kept between runs.
        /// </param>
        public DemozooProvider(IMediaCatalogueTransport transport, string cacheDirectory)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _cacheDirectory = cacheDirectory ?? throw new ArgumentNullException(nameof(cacheDirectory));
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "Demozoo";

        /// <inheritdoc />
        public string HomePage => "https://demozoo.org/";

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities =>
            MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Pictures | MediaCatalogueCapabilities.Indexed;

        /// <summary>
        /// The pause between two index pages: 300 ms. Tests set zero.
        /// </summary>
        public TimeSpan PagePause { get; set; } = TimeSpan.FromMilliseconds(300);

        /// <inheritdoc />
        public void UseParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
            if (parameters == null)
            {
                throw new ArgumentNullException(nameof(parameters));
            }
            CheckRoot(root);
            string? key = null;
            IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
            while (e.MoveNext())
            {
                if (string.Equals(e.Current.Key, ApiKeyParameter, StringComparison.OrdinalIgnoreCase))
                {
                    key = e.Current.Value;
                }
                else
                {
                    throw new ArgumentException(DisplayName + " does not take \"" + e.Current.Key + "\"; it takes " + ApiKeyParameter + " (root " + root + ").", nameof(parameters));
                }
            }
            lock (_lock)
            {
                if (string.IsNullOrEmpty(key))
                {
                    _keys.Remove(root);
                }
                else
                {
                    _keys[root] = key;
                    _siteKey = key;
                }
            }
        }

        /// <inheritdoc />
        /// <exception cref="NotSupportedException">
        /// Always: Demozoo has no folder tree.
        /// </exception>
        public MediaCatalogueFolder Browse(string root, string path)
        {
            throw new NotSupportedException("Demozoo has no folder tree to browse; search it instead.");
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
            string json = _transport.GetText(WithKey(DetailUrl + item.Path + "/?format=json", KeyFor(item.Root)));
            return ParseDetail(item, json);
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            // Another host serves the bytes; no checksum is known.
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
            // Typing a production means its detail call; never done in the background here.
            return Array.Empty<MediaCatalogueItem>();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
            // Not recorded: the next detail call gives the links again.
        }

        /// <inheritdoc />
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            IndexState old = LoadOrBuildIndex(root, progress, null);
            if (!deep)
            {
                // The first page carries the whole count; a changed count is a change.
                string json = _transport.GetText(WithKey(FirstPageUrl(root), KeyFor(root)));
                ParsePage(root, json, out long count, out _);
                int changes = (int)Math.Abs(count - old.Count);
                lock (_lock)
                {
                    old.CheckedAtUtc = DateTime.UtcNow;
                    WriteIndex(root, old);
                }
                return changes;
            }
            IndexState fresh = BuildFresh(root, progress, null);
            int differences = CountDifferences(old.Items, fresh.Items);
            lock (_lock)
            {
                _indexes[root] = fresh;
                WriteIndex(root, fresh);
            }
            return differences;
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
        /// Checks a root: <c>name=number</c> pairs joined by <c>&amp;</c>, with only
        /// <c>platform</c> and <c>production_type</c> as names. The site ignores an unknown
        /// filter and answers with everything, so a mistyped root is refused here instead.
        /// </summary>
        /// <param name="root">
        /// The root.
        /// </param>
        /// <exception cref="ArgumentException">
        /// A name other than the two, a value that is not a number, or an empty root.
        /// </exception>
        public static void CheckRoot(string root)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                throw new ArgumentException("A Demozoo root names a platform, for example platform=3 (Commodore 64).", nameof(root));
            }
            string[] pairs = root.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                string name = eq < 0 ? pairs[i] : pairs[i].Substring(0, eq);
                string value = eq < 0 ? string.Empty : pairs[i].Substring(eq + 1);
                if (name != "platform" && name != "production_type")
                {
                    throw new ArgumentException("A Demozoo root takes platform and production_type only; \"" + name + "\" would be ignored by the site and list everything.", nameof(root));
                }
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    throw new ArgumentException("A Demozoo " + name + " is a number; \"" + value + "\" is not.", nameof(root));
                }
            }
        }

        /// <summary>
        /// The first index page for a root.
        /// </summary>
        /// <param name="root">
        /// The root.
        /// </param>
        /// <returns>
        /// The URL.
        /// </returns>
        public static string FirstPageUrl(string root)
        {
            return ListUrl + root;
        }

        /// <summary>
        /// Adds the key to a URL when there is one.
        /// </summary>
        /// <param name="url">
        /// The URL.
        /// </param>
        /// <param name="apiKey">
        /// The key, or null.
        /// </param>
        /// <returns>
        /// The URL to fetch.
        /// </returns>
        public static string WithKey(string url, string? apiKey)
        {
            return string.IsNullOrEmpty(apiKey) ? url : url + "&api_key=" + Uri.EscapeDataString(apiKey);
        }

        /// <summary>
        /// Reads one list page.
        /// </summary>
        /// <param name="root">
        /// The root the page belongs to.
        /// </param>
        /// <param name="json">
        /// The page.
        /// </param>
        /// <param name="count">
        /// The whole count the site reports.
        /// </param>
        /// <param name="next">
        /// The next page's URL, or null on the last page.
        /// </param>
        /// <returns>
        /// The productions on the page, untyped.
        /// </returns>
        public static MediaCatalogueItem[] ParsePage(string root, string json, out long count, out string? next)
        {
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement top = doc.RootElement;
            count = top.TryGetProperty("count", out JsonElement c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : 0;
            next = top.TryGetProperty("next", out JsonElement n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            if (!top.TryGetProperty("results", out JsonElement results) || results.ValueKind != JsonValueKind.Array)
            {
                return items.ToArray();
            }
            JsonElement.ArrayEnumerator e = results.EnumerateArray();
            while (e.MoveNext())
            {
                JsonElement r = e.Current;
                if (!r.TryGetProperty("id", out JsonElement idEl) || idEl.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }
                string id = idEl.GetInt64().ToString(CultureInfo.InvariantCulture);
                string title = ReadString(r, "title") ?? string.Empty;
                string authors = JoinNames(r, "author_nicks");
                int year = YearOf(ReadString(r, "release_date"));
                string kind = FirstName(r, "types");
                items.Add(new MediaCatalogueItem(Id, root, id, title, authors, year, string.Empty, null, null, null, kind));
            }
            return items.ToArray();
        }

        /// <summary>
        /// Reads a production's detail: its usable download links as files, its screenshots
        /// as pictures.
        /// </summary>
        /// <param name="item">
        /// The production.
        /// </param>
        /// <param name="json">
        /// The detail reply.
        /// </param>
        /// <returns>
        /// The release.
        /// </returns>
        public static MediaCatalogueRelease ParseDetail(MediaCatalogueItem item, string json)
        {
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            List<MediaCatalogueFile> pictures = new List<MediaCatalogueFile>();
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement top = doc.RootElement;
            if (top.TryGetProperty("download_links", out JsonElement links) && links.ValueKind == JsonValueKind.Array)
            {
                JsonElement.ArrayEnumerator e = links.EnumerateArray();
                while (e.MoveNext())
                {
                    string? url = ReadString(e.Current, "url");
                    if (url == null)
                    {
                        continue;
                    }
                    string? usable = UsableDownloadUrl(url);
                    if (usable == null)
                    {
                        continue;
                    }
                    string name = Uri.UnescapeDataString(MediaIndexFile.LastSegment(usable.TrimEnd('/')));
                    files.Add(new MediaCatalogueFile(Id, item.Path + "/" + name, name, -1, null, usable));
                }
            }
            if (top.TryGetProperty("screenshots", out JsonElement shots) && shots.ValueKind == JsonValueKind.Array)
            {
                JsonElement.ArrayEnumerator e = shots.EnumerateArray();
                while (e.MoveNext())
                {
                    string? url = ReadString(e.Current, "standard_url") ?? ReadString(e.Current, "original_url");
                    if (url != null)
                    {
                        string name = MediaIndexFile.LastSegment(url);
                        pictures.Add(new MediaCatalogueFile(Id, item.Path + "/" + name, name, -1, null, url));
                    }
                }
            }
            return new MediaCatalogueRelease(item, files.ToArray(), pictures.ToArray());
        }

        /// <summary>
        /// The URL to fetch a linked file from, or null when the link is not used: a scene.org
        /// page link becomes its file link; CSDb's download paths are closed to robots.
        /// </summary>
        /// <param name="url">
        /// A download link.
        /// </param>
        /// <returns>
        /// The URL, or null.
        /// </returns>
        public static string? UsableDownloadUrl(string url)
        {
            if (url.IndexOf("csdb.dk", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return null;
            }
            const string view = "https://files.scene.org/view/";
            if (url.StartsWith(view, StringComparison.OrdinalIgnoreCase))
            {
                return "https://files.scene.org/get/" + url.Substring(view.Length);
            }
            return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
        }

        private static string? ReadString(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        private static string JoinNames(JsonElement r, string property)
        {
            if (!r.TryGetProperty(property, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }
            List<string> names = new List<string>();
            JsonElement.ArrayEnumerator e = arr.EnumerateArray();
            while (e.MoveNext())
            {
                string? name = ReadString(e.Current, "name");
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }
            }
            return string.Join(", ", names);
        }

        private static string FirstName(JsonElement r, string property)
        {
            if (!r.TryGetProperty(property, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return string.Empty;
            }
            JsonElement.ArrayEnumerator e = arr.EnumerateArray();
            return e.MoveNext() ? ReadString(e.Current, "name") ?? string.Empty : string.Empty;
        }

        private static int YearOf(string? date)
        {
            return date != null && date.Length >= 4 && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? year : 0;
        }

        private static bool Matches(MediaCatalogueItem item, string[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (item.Title.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0
                    && item.Publisher.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static int CountDifferences(List<MediaCatalogueItem> old, List<MediaCatalogueItem> fresh)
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

        private string? KeyFor(string root)
        {
            lock (_lock)
            {
                return _keys.TryGetValue(root, out string? key) ? key : _siteKey;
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
            IndexState fresh = BuildFresh(root, progress, partial);
            lock (_lock)
            {
                _indexes[root] = fresh;
                WriteIndex(root, fresh);
            }
            return fresh;
        }

        private IndexState BuildFresh(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            CheckRoot(root);
            IndexState state = new IndexState { CheckedAtUtc = DateTime.UtcNow };
            string? key = KeyFor(root);
            string? url = FirstPageUrl(root);
            int page = 0;
            while (url != null)
            {
                if (page > 0)
                {
                    Thread.Sleep(PagePause);
                }
                page++;
                string json;
                try
                {
                    json = _transport.GetText(WithKey(url, key));
                }
                catch (System.Net.Http.HttpRequestException ex) when (key == null)
                {
                    throw new InvalidOperationException("Demozoo refused the request (" + ex.Message + "). Since 1 November 2026 its API needs a key: make one under your Demozoo account, then start RetroCore with --demozoo-key <key>, add demozoo-key=<key> to its preferences.txt, or put apikey=... in the entry's params in online-sources.json.", ex);
                }
                MediaCatalogueItem[] items = ParsePage(root, json, out long count, out string? next);
                state.Count = count;
                state.Items.AddRange(items);
                progress?.Invoke("Demozoo page " + page.ToString(CultureInfo.InvariantCulture), state.Items.Count, count);
                partial?.Invoke(state.Items.ToArray());
                url = next;
            }
            return state;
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
                state.Count = top.TryGetProperty("count", out JsonElement c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : 0;
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    MediaCatalogueItem read = MediaIndexFile.ReadItem(e.Current, Id, root, p => p);
                    string kind = ReadString(e.Current, "kind") ?? string.Empty;
                    state.Items.Add(new MediaCatalogueItem(Id, root, read.Path, read.Title, read.Publisher, read.Year, read.Flags, null, null, null, kind));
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
            w.WriteNumber("count", state.Count);
            w.WriteString("checkedAtUtc", state.CheckedAtUtc.ToString("o", CultureInfo.InvariantCulture));
            w.WriteStartArray("items");
            for (int i = 0; i < state.Items.Count; i++)
            {
                // The shared shape, plus the production kind, which is this site's category.
                MediaCatalogueItem it = state.Items[i];
                w.WriteStartObject();
                w.WriteString("path", it.Path);
                w.WriteString("title", it.Title);
                w.WriteString("publisher", it.Publisher);
                w.WriteNumber("year", it.Year);
                w.WriteString("flags", it.Flags);
                w.WriteString("kind", it.Category);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        /// <summary>
        /// One root's index in memory.
        /// </summary>
        private sealed class IndexState
        {
            public readonly List<MediaCatalogueItem> Items = new List<MediaCatalogueItem>();

            public long Count;

            public DateTime CheckedAtUtc;
        }
    }
}
