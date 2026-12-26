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

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// The World of Dragon software archive: a folder tree served by a JSON listing endpoint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Verified by hand on 2026-10-31. <c>POST index.php</c> with form fields
    /// <c>action=files</c> and <c>dir=path</c> and <c>Accept: application/json</c> returns one
    /// object whose <c>files</c> member maps each entry name to
    /// <c>{ basename, is_dir, ext, filesize, url_path }</c>. A GET with the same fields returns
    /// HTML, so POST it is. The file bytes are at the browse base URL plus the URL-encoded
    /// <c>url_path</c>. This is the site's own internal endpoint, not a published API, so it may
    /// change without notice.
    /// </para>
    /// <para>
    /// Tree shape measured on the same day: the Dragon root (<c>downloads/Software/Dragon</c>) has
    /// 252 publisher folders, a publisher such as Dragon Data Ltd has 92 title folders plus a few
    /// loose zips and scans, and a title folder holds the <c>.cas</c>, a <c>.wav</c>, cover and
    /// inlay scans and screenshots. The CoCo root (<c>downloads/Software/CoCo</c>) is flatter: 8
    /// category folders and 122 zips directly in the root, and a category folder holds zips only.
    /// </para>
    /// <para>
    /// The search index therefore walks exactly two levels: the root, then each folder in it. A
    /// folder at the second level is a release whose files are fetched when the user picks it; a
    /// loose file at either level is a release of one file. That is 1 + 252 requests for Dragon
    /// and 1 + 8 for CoCo, once, after which the index is answered from disk.
    /// </para>
    /// <para>
    /// Measured 2026-10-31: the Dragon root holds 1547 title folders and 228 loose files under its
    /// 252 publisher folders. A title folder's file types (its <c>.cas</c>, <c>.rom</c>, <c>.vdk</c>)
    /// are known only once it is listed, so the index records them per release as they are seen
    /// (<see cref="RecordExtensions"/>) and offers the rest to a background typer
    /// (<see cref="UntypedItems"/>): one request per release, once.
    /// </para>
    /// <para>
    /// Every listing entry carries <c>mtime</c>. The index keeps it for every folder it has seen,
    /// so <see cref="CheckForUpdates"/> can list the root (one request), re-list only the publisher
    /// folders whose time changed, and drop the recorded types only of the title folders whose own
    /// time changed. A deep check re-lists every publisher folder as well, which sees a file
    /// replaced inside a title folder; that costs the same 253 requests as a rebuild but keeps
    /// every type already recorded.
    /// </para>
    /// </remarks>
    public sealed class WorldOfDragonProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>.
        /// </summary>
        public const string Id = "worldofdragon";

        private const string BrowseBaseUrl = "https://archive.worldofdragon.org/browse/";

        private const string EndpointUrl = BrowseBaseUrl + "index.php";

        private const string AcceptJson = "application/json";

        /// <summary>
        /// Guards the in-memory indexes and the index files; typing runs on a background thread
        /// while the user searches on another.
        /// </summary>
        private readonly object _lock = new object();

        /// <summary>
        /// The loaded index per root, so a search after the first reads no file.
        /// </summary>
        private readonly Dictionary<string, IndexState> _indexes = new Dictionary<string, IndexState>(StringComparer.Ordinal);

        /// <summary>
        /// Extensions that are documents or junk rather than something to mount, kept out of the search index.
        /// </summary>
        private static readonly string[] s_skipExtensions = { "pdf", "txt", "doc", "docx", "html", "htm", "md", "filepart", "wav", "mp3" };

        private readonly IMediaCatalogueTransport _transport;

        private readonly string _cacheDirectory;

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="transport">
        /// The HTTP seam.
        /// </param>
        /// <param name="cacheDirectory">
        /// Where the per-root search index files are kept; created when missing.
        /// </param>
        public WorldOfDragonProvider(IMediaCatalogueTransport transport, string cacheDirectory)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _cacheDirectory = cacheDirectory ?? throw new ArgumentNullException(nameof(cacheDirectory));
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "World of Dragon";

        /// <inheritdoc />
        public string HomePage => "https://worldofdragon.org/";

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities =>
            MediaCatalogueCapabilities.Browse | MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Pictures | MediaCatalogueCapabilities.Indexed;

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
        public MediaCatalogueFolder Browse(string root, string path)
        {
            string dir = string.IsNullOrEmpty(path) ? root : path;
            string json = _transport.PostFormText(EndpointUrl, BuildListingForm(dir), AcceptJson);
            return ParseFolder(root, dir, json);
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            IndexState state = LoadOrBuildIndex(root, progress, null);
            List<MediaCatalogueItem> hits = new List<MediaCatalogueItem>();
            lock (_lock)
            {
                List<MediaCatalogueItem> index = state.Items;
                for (int i = 0; i < index.Count; i++)
                {
                    MediaCatalogueItem item = index[i];
                    if (query.Words.Length == 0 || query.Matches(item.Title + " " + item.Publisher))
                    {
                        hits.Add(item);
                        if (query.MaxResults > 0 && hits.Count >= query.MaxResults)
                        {
                            break;
                        }
                    }
                }
            }
            return hits.ToArray();
        }

        /// <inheritdoc />
        public MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item)
        {
            if (item.SingleFile != null)
            {
                return new MediaCatalogueRelease(item, new[] { item.SingleFile }, Array.Empty<MediaCatalogueFile>());
            }

            MediaCatalogueFolder folder = Browse(item.Root, item.Path);
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            List<MediaCatalogueFile> pictures = new List<MediaCatalogueFile>();
            for (int i = 0; i < folder.Files.Length; i++)
            {
                MediaCatalogueFile f = folder.Files[i];
                if (f.IsPicture)
                {
                    pictures.Add(f);
                }
                else
                {
                    files.Add(f);
                }
            }
            return new MediaCatalogueRelease(item, files.ToArray(), pictures.ToArray());
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            // World of Dragon gives no checksum, so the shared step only does the side-file rename.
            ProviderDownload.ToFile(_transport, file, destinationPath, progress);
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
            lock (_lock)
            {
                _indexes.Remove(root);
                string path = IndexPathFor(root);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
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
            IndexState? state = TryLoad(root);
            if (state == null)
            {
                return Array.Empty<MediaCatalogueItem>();
            }
            List<MediaCatalogueItem> untyped = new List<MediaCatalogueItem>();
            lock (_lock)
            {
                for (int i = 0; i < state.Items.Count; i++)
                {
                    if (!state.Items[i].HasKnownExtensions)
                    {
                        untyped.Add(state.Items[i]);
                    }
                }
            }
            return untyped.ToArray();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            IndexState? state = TryLoad(item.Root);
            if (state == null)
            {
                return;
            }
            lock (_lock)
            {
                for (int i = 0; i < state.Items.Count; i++)
                {
                    if (state.Items[i].Path == item.Path)
                    {
                        state.Items[i] = state.Items[i].WithExtensions(extensions);
                        WriteIndex(IndexPathFor(item.Root), item.Root, state);
                        return;
                    }
                }
            }
        }

        /// <inheritdoc />
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            IndexState? state = TryLoad(root);
            if (state == null)
            {
                // No index yet: building it is the whole update.
                LoadOrBuildIndex(root, progress, null);
                return 0;
            }

            progress?.Invoke("Checking " + root, 0, 0);
            Dictionary<string, long> seenTimes = new Dictionary<string, long>(StringComparer.Ordinal);
            MediaCatalogueFolder top = ListFolder(root, root, seenTimes);
            int changes = 0;
            lock (_lock)
            {
                // Root-level loose files: replace them as a set and count the difference.
                changes += ReplaceFileItems(state, root, root, top, isRootLevel: true);

                // Publisher folders that vanished take their title folders and files with them.
                List<string> gone = new List<string>();
                Dictionary<string, long>.Enumerator known = state.FolderTimes.GetEnumerator();
                while (known.MoveNext())
                {
                    string path = known.Current.Key;
                    if (IsRootLevel(root, path) && !seenTimes.ContainsKey(path))
                    {
                        gone.Add(path);
                    }
                }
                for (int i = 0; i < gone.Count; i++)
                {
                    changes += RemoveUnder(state, gone[i]);
                }

                // Publisher folders that are new or changed (or all of them on a deep check) are listed again.
                for (int i = 0; i < top.Folders.Length; i++)
                {
                    string path = top.Folders[i].Path;
                    seenTimes.TryGetValue(path, out long now);
                    bool changed = !state.FolderTimes.TryGetValue(path, out long before) || before != now;
                    if (!changed && !deep)
                    {
                        continue;
                    }
                    progress?.Invoke("Listing " + top.Folders[i].Title, i + 1, top.Folders.Length);
                    Dictionary<string, long> titleTimes = new Dictionary<string, long>(StringComparer.Ordinal);
                    MediaCatalogueFolder level2 = ListFolder(root, path, titleTimes);
                    changes += MergeTitleFolders(state, path, level2, titleTimes);
                    changes += ReplaceFileItems(state, root, path, level2, isRootLevel: false);
                    state.FolderTimes[path] = now;
                }

                state.CheckedAtUtc = DateTime.UtcNow;
                WriteIndex(IndexPathFor(root), root, state);
            }
            progress?.Invoke("Index checked", changes, changes);
            return changes;
        }

        /// <inheritdoc />
        public DateTime? IndexCheckedAtUtc(string root)
        {
            IndexState? state = TryLoad(root);
            return state?.CheckedAtUtc;
        }

        /// <summary>
        /// Builds the form body for one folder listing.
        /// </summary>
        /// <param name="dir">
        /// The site-relative folder path.
        /// </param>
        /// <returns>
        /// The URL-encoded form body.
        /// </returns>
        public static string BuildListingForm(string dir)
        {
            return "action=files&dir=" + Uri.EscapeDataString(dir);
        }

        /// <summary>
        /// Turns a site-relative <c>url_path</c> into the download URL, encoding each segment and keeping the slashes.
        /// </summary>
        /// <param name="urlPath">
        /// The <c>url_path</c> field from a listing.
        /// </param>
        /// <returns>
        /// The absolute download URL.
        /// </returns>
        public static string BuildDownloadUrl(string urlPath)
        {
            string[] segments = urlPath.Split('/');
            StringBuilder sb = new StringBuilder(BrowseBaseUrl, BrowseBaseUrl.Length + urlPath.Length * 2);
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
        /// Parses one listing reply into a folder.
        /// </summary>
        /// <param name="root">
        /// The machine's declared root.
        /// </param>
        /// <param name="dir">
        /// The folder that was listed.
        /// </param>
        /// <param name="json">
        /// The reply body.
        /// </param>
        /// <returns>
        /// The folder.
        /// </returns>
        public static MediaCatalogueFolder ParseFolder(string root, string dir, string json)
        {
            return ParseFolder(root, dir, json, null);
        }

        /// <summary>
        /// Parses one listing reply, and records each entry's <c>mtime</c> when asked.
        /// </summary>
        /// <param name="root">
        /// The machine's declared root.
        /// </param>
        /// <param name="dir">
        /// The folder the reply lists.
        /// </param>
        /// <param name="json">
        /// The reply body.
        /// </param>
        /// <param name="times">
        /// Receives each folder entry's <c>mtime</c> by its path, for the change check; null when not wanted.
        /// </param>
        /// <returns>
        /// The folders and files in it.
        /// </returns>
        public static MediaCatalogueFolder ParseFolder(string root, string dir, string json, Dictionary<string, long>? times)
        {
            List<MediaCatalogueItem> folders = new List<MediaCatalogueItem>();
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            string parentName = LastSegment(dir);

            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                if (!doc.RootElement.TryGetProperty("files", out JsonElement entries) || entries.ValueKind != JsonValueKind.Object)
                {
                    return new MediaCatalogueFolder(dir, folders.ToArray(), files.ToArray());
                }

                JsonElement.ObjectEnumerator e = entries.EnumerateObject();
                while (e.MoveNext())
                {
                    JsonElement entry = e.Current.Value;
                    string basename = GetString(entry, "basename") ?? e.Current.Name;
                    string urlPath = GetString(entry, "url_path") ?? (dir + "/" + basename);
                    bool isDir = entry.TryGetProperty("is_dir", out JsonElement d) && d.ValueKind == JsonValueKind.True;

                    if (isDir)
                    {
                        folders.Add(MakeFolderItem(root, urlPath, basename, parentName));
                        if (times != null)
                        {
                            times[urlPath] = entry.TryGetProperty("mtime", out JsonElement mt) && mt.ValueKind == JsonValueKind.Number ? mt.GetInt64() : 0;
                        }
                    }
                    else
                    {
                        long size = -1;
                        if (entry.TryGetProperty("filesize", out JsonElement s) && s.ValueKind == JsonValueKind.Number)
                        {
                            size = s.GetInt64();
                        }
                        files.Add(new MediaCatalogueFile(Id, urlPath, basename, size, null, BuildDownloadUrl(urlPath)));
                    }
                }
            }

            return new MediaCatalogueFolder(dir, folders.ToArray(), files.ToArray());
        }

        private static MediaCatalogueItem MakeFolderItem(string root, string path, string basename, string parentName)
        {
            MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(basename, stripExtension: false);
            // A title folder under a publisher folder: the publisher is the folder above it unless
            // the name itself says otherwise. The root's own folders (publishers, categories) have
            // no parent of interest, so their publisher stays empty.
            string publisher = parsed.Publisher.Length > 0 ? parsed.Publisher : (IsRootLevel(root, path) ? string.Empty : parentName);
            string category = CategoryFolderOf(root, path, out string categoryFolder);
            if (category.Length > 0 && publisher == categoryFolder)
            {
                // The folder above is a category, not a publisher.
                publisher = string.Empty;
            }
            return new MediaCatalogueItem(Id, root, path, parsed.Title, publisher, parsed.Year, parsed.Flags, null, null, null, category);
        }

        private static MediaCatalogueItem MakeFileItem(string root, MediaCatalogueFile file, string parentName)
        {
            MediaFileNameParser.ParsedName parsed = MediaFileNameParser.Parse(file.FileName, stripExtension: true);
            string publisher = parsed.Publisher.Length > 0 ? parsed.Publisher : (IsRootLevel(root, file.Path) ? string.Empty : parentName);
            string category = CategoryFolderOf(root, file.Path, out string categoryFolder);
            if (category.Length > 0 && publisher == categoryFolder)
            {
                publisher = string.Empty;
            }
            return new MediaCatalogueItem(Id, root, file.Path, parsed.Title, publisher, parsed.Year, parsed.Flags, file, new[] { file.Extension }, null, category);
        }

        /// <summary>
        /// The category a release sits under, when the root's first folder level is a category
        /// folder rather than a publisher.
        /// </summary>
        /// <remarks>
        /// Measured 2026-10-31: the CoCo root holds <c>CoCo_Disk_Applications</c>,
        /// <c>CoCo_Disk_Demos</c>, <c>CoCo_Disk_Games</c>, <c>CoCo_Disk_Magazines</c>,
        /// <c>CoCo_Disk_Operating_Systems</c>, <c>CoCo_Disk_Programming</c>,
        /// <c>CoCo_Disk_Utilities</c> and one publisher, <c>Microdeal</c>. The Dragon root holds
        /// only publishers. So a first-level folder whose name starts with the root's last part and
        /// an underscore is a category; the category word is the rest with spaces for the
        /// underscores (<c>Disk Demos</c>). A folder at the root level itself gets no category.
        /// </remarks>
        /// <param name="root">
        /// The site root, such as <c>downloads/Software/CoCo</c>.
        /// </param>
        /// <param name="path">
        /// The release path.
        /// </param>
        /// <param name="folderName">
        /// Receives the category folder's own name, or empty.
        /// </param>
        /// <returns>
        /// The category word, or empty.
        /// </returns>
        public static string CategoryFolderOf(string root, string path, out string folderName)
        {
            folderName = string.Empty;
            string prefix = root.TrimEnd('/') + "/";
            if (!path.StartsWith(prefix, StringComparison.Ordinal))
            {
                return string.Empty;
            }
            int end = path.IndexOf('/', prefix.Length);
            if (end < 0)
            {
                // The path is a root-level entry: it is the category folder, not inside one.
                return string.Empty;
            }
            string first = path.Substring(prefix.Length, end - prefix.Length);
            int lastSlash = root.TrimEnd('/').LastIndexOf('/');
            string rootLast = root.TrimEnd('/').Substring(lastSlash + 1);
            string marker = rootLast + "_";
            if (rootLast.Length == 0 || !first.StartsWith(marker, StringComparison.Ordinal) || first.Length == marker.Length)
            {
                return string.Empty;
            }
            folderName = first;
            return first.Substring(marker.Length).Replace('_', ' ');
        }

        private static bool IsRootLevel(string root, string path)
        {
            // "root/Name" has exactly one slash more than the root.
            int rootSlashes = CountChar(root, '/');
            return CountChar(path, '/') == rootSlashes + 1;
        }

        private IndexState LoadOrBuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            IndexState? cached = TryLoad(root);
            if (cached != null)
            {
                if (partial != null)
                {
                    lock (_lock)
                    {
                        partial(cached.Items.ToArray());
                    }
                }
                return cached;
            }

            IndexState state = new IndexState();
            progress?.Invoke("Listing " + root, 0, 0);
            MediaCatalogueFolder top = ListFolder(root, root, state.FolderTimes);
            AddFileItems(state.Items, root, top);
            partial?.Invoke(state.Items.ToArray());
            for (int i = 0; i < top.Folders.Length; i++)
            {
                MediaCatalogueItem folderItem = top.Folders[i];
                progress?.Invoke("Listing " + folderItem.Title, i + 1, top.Folders.Length);
                MediaCatalogueFolder level2 = ListFolder(root, folderItem.Path, state.FolderTimes);
                for (int j = 0; j < level2.Folders.Length; j++)
                {
                    state.Items.Add(level2.Folders[j]);
                }
                AddFileItems(state.Items, root, level2);
                // The list on screen grows with every publisher listed, as decided 2026-10-31.
                partial?.Invoke(state.Items.ToArray());
            }
            state.CheckedAtUtc = DateTime.UtcNow;
            lock (_lock)
            {
                _indexes[root] = state;
                WriteIndex(IndexPathFor(root), root, state);
            }
            progress?.Invoke("Index ready", state.Items.Count, state.Items.Count);
            return state;
        }

        /// <summary>
        /// The index for a root from memory or disk, or null when it has never been built.
        /// </summary>
        /// <param name="root">
        /// The machine's declared root.
        /// </param>
        /// <returns>
        /// The index, or null.
        /// </returns>
        private IndexState? TryLoad(string root)
        {
            lock (_lock)
            {
                if (_indexes.TryGetValue(root, out IndexState? inMemory))
                {
                    return inMemory;
                }
                IndexState? onDisk = TryReadIndex(IndexPathFor(root), root);
                if (onDisk != null)
                {
                    _indexes[root] = onDisk;
                }
                return onDisk;
            }
        }

        /// <summary>
        /// Lists one folder and records the <c>mtime</c> of every folder entry in it.
        /// </summary>
        private MediaCatalogueFolder ListFolder(string root, string dir, Dictionary<string, long> times)
        {
            string json = _transport.PostFormText(EndpointUrl, BuildListingForm(dir), AcceptJson);
            return ParseFolder(root, dir, json, times);
        }

        /// <summary>
        /// Brings the title folders under one publisher folder up to date: a new one is added
        /// untyped, a vanished one is removed, one whose <c>mtime</c> changed loses its recorded
        /// types, and an unchanged one keeps them.
        /// </summary>
        /// <returns>
        /// How many title folders were added, removed or changed.
        /// </returns>
        private static int MergeTitleFolders(IndexState state, string publisherPath, MediaCatalogueFolder level2, Dictionary<string, long> titleTimes)
        {
            int changes = 0;
            string prefix = publisherPath + "/";

            // Existing title folders under this publisher, by path.
            Dictionary<string, int> existing = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < state.Items.Count; i++)
            {
                MediaCatalogueItem it = state.Items[i];
                if (it.SingleFile == null && it.Path.StartsWith(prefix, StringComparison.Ordinal) && it.Path.IndexOf('/', prefix.Length) < 0)
                {
                    existing[it.Path] = i;
                }
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < level2.Folders.Length; i++)
            {
                MediaCatalogueItem fresh = level2.Folders[i];
                seen.Add(fresh.Path);
                titleTimes.TryGetValue(fresh.Path, out long now);
                if (existing.TryGetValue(fresh.Path, out int at))
                {
                    bool sameTime = state.FolderTimes.TryGetValue(fresh.Path, out long before) && before == now;
                    if (!sameTime)
                    {
                        // Something inside changed: keep the entry, forget what was in it.
                        state.Items[at] = fresh;
                        changes++;
                    }
                }
                else
                {
                    state.Items.Add(fresh);
                    changes++;
                }
                state.FolderTimes[fresh.Path] = now;
            }

            // Title folders that are no longer listed.
            for (int i = state.Items.Count - 1; i >= 0; i--)
            {
                MediaCatalogueItem it = state.Items[i];
                if (it.SingleFile == null && existing.ContainsKey(it.Path) && !seen.Contains(it.Path))
                {
                    state.Items.RemoveAt(i);
                    state.FolderTimes.Remove(it.Path);
                    changes++;
                }
            }
            return changes;
        }

        /// <summary>
        /// Replaces the loose-file releases directly in one folder with what the site lists now.
        /// </summary>
        /// <returns>
        /// How many file releases were added or removed.
        /// </returns>
        private static int ReplaceFileItems(IndexState state, string root, string dir, MediaCatalogueFolder folder, bool isRootLevel)
        {
            string prefix = dir + "/";
            Dictionary<string, long> before = new Dictionary<string, long>(StringComparer.Ordinal);
            for (int i = state.Items.Count - 1; i >= 0; i--)
            {
                MediaCatalogueItem it = state.Items[i];
                if (it.SingleFile != null && it.Path.StartsWith(prefix, StringComparison.Ordinal) && it.Path.IndexOf('/', prefix.Length) < 0)
                {
                    before[it.Path] = it.SingleFile.SizeBytes;
                    state.Items.RemoveAt(i);
                }
            }
            List<MediaCatalogueItem> now = new List<MediaCatalogueItem>();
            AddFileItems(now, root, folder);
            int changes = 0;
            for (int i = 0; i < now.Count; i++)
            {
                MediaCatalogueItem it = now[i];
                if (!before.TryGetValue(it.Path, out long size) || size != it.SingleFile!.SizeBytes)
                {
                    changes++;
                }
                before.Remove(it.Path);
                state.Items.Add(it);
            }
            // Whatever is left in "before" was removed from the site.
            changes += before.Count;
            return changes;
        }

        /// <summary>
        /// Removes every release and folder time under a vanished folder.
        /// </summary>
        /// <returns>
        /// How many releases went.
        /// </returns>
        private static int RemoveUnder(IndexState state, string folderPath)
        {
            string prefix = folderPath + "/";
            int removed = 0;
            for (int i = state.Items.Count - 1; i >= 0; i--)
            {
                if (state.Items[i].Path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    state.Items.RemoveAt(i);
                    removed++;
                }
            }
            List<string> times = new List<string>();
            Dictionary<string, long>.Enumerator e = state.FolderTimes.GetEnumerator();
            while (e.MoveNext())
            {
                if (e.Current.Key == folderPath || e.Current.Key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    times.Add(e.Current.Key);
                }
            }
            for (int i = 0; i < times.Count; i++)
            {
                state.FolderTimes.Remove(times[i]);
            }
            return removed;
        }

        private static void AddFileItems(List<MediaCatalogueItem> items, string root, MediaCatalogueFolder folder)
        {
            string parentName = LastSegment(folder.Path);
            for (int i = 0; i < folder.Files.Length; i++)
            {
                MediaCatalogueFile f = folder.Files[i];
                if (f.IsPicture || IsSkipped(f.Extension))
                {
                    continue;
                }
                items.Add(MakeFileItem(root, f, parentName));
            }
        }

        private static bool IsSkipped(string extension)
        {
            for (int i = 0; i < s_skipExtensions.Length; i++)
            {
                if (s_skipExtensions[i] == extension)
                {
                    return true;
                }
            }
            return false;
        }

        private string IndexPathFor(string root)
        {
            return MediaIndexFile.PathFor(_cacheDirectory, Id, root);
        }

        private static IndexState? TryReadIndex(string indexPath, string root)
        {
            if (!File.Exists(indexPath))
            {
                return null;
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(indexPath));
                JsonElement top = doc.RootElement;
                if (!MediaIndexFile.TryReadCheckedAt(top, out DateTime when))
                {
                    return null;
                }
                if (!top.TryGetProperty("items", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }
                IndexState state = new IndexState { CheckedAtUtc = when };
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    MediaCatalogueItem read = MediaIndexFile.ReadItem(e.Current, Id, root, BuildDownloadUrl);
                    string itemPublisher = read.Publisher;
                    // The category comes from the path, so an index written before categories were
                    // read gets them too, and loses the category folder it had taken for a publisher.
                    string itemCategory = CategoryFolderOf(root, read.Path, out string categoryFolder);
                    if (itemCategory.Length > 0 && itemPublisher == categoryFolder)
                    {
                        itemPublisher = string.Empty;
                    }
                    state.Items.Add(new MediaCatalogueItem(Id, root, read.Path, read.Title, itemPublisher, read.Year, read.Flags,
                        read.SingleFile, read.KnownExtensions, null, itemCategory));
                }
                if (top.TryGetProperty("folderTimes", out JsonElement ft) && ft.ValueKind == JsonValueKind.Object)
                {
                    JsonElement.ObjectEnumerator fo = ft.EnumerateObject();
                    while (fo.MoveNext())
                    {
                        if (fo.Current.Value.ValueKind == JsonValueKind.Number)
                        {
                            state.FolderTimes[fo.Current.Name] = fo.Current.Value.GetInt64();
                        }
                    }
                }
                return state;
            }
            catch (JsonException)
            {
                // A damaged index is rebuilt from the site.
                return null;
            }
        }

        private static void WriteIndex(string indexPath, string root, IndexState state)
        {
            string? folder = Path.GetDirectoryName(indexPath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }
            using FileStream stream = new FileStream(indexPath, FileMode.Create, FileAccess.Write, FileShare.None);
            using Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
            w.WriteStartObject();
            w.WriteString("site", Id);
            w.WriteString("root", root);
            w.WriteString("checkedAtUtc", state.CheckedAtUtc.ToString("o", CultureInfo.InvariantCulture));
            w.WriteStartArray("items");
            List<MediaCatalogueItem> items = state.Items;
            for (int i = 0; i < items.Count; i++)
            {
                MediaIndexFile.WriteItem(w, items[i]);
            }
            w.WriteEndArray();
            w.WriteStartObject("folderTimes");
            Dictionary<string, long>.Enumerator e = state.FolderTimes.GetEnumerator();
            while (e.MoveNext())
            {
                w.WriteNumber(e.Current.Key, e.Current.Value);
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }

        private static string? GetString(JsonElement element, string name)
        {
            if (element.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String)
            {
                return v.GetString();
            }
            return null;
        }

        private static string LastSegment(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        private static int CountChar(string s, char c)
        {
            int n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == c)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// One root's index: its releases, the <c>mtime</c> of every folder seen while building it,
        /// and when it was last fetched or checked against the site.
        /// </summary>
        private sealed class IndexState
        {
            /// <summary>
            /// The releases, in listing order. Entries are replaced in place when typed or changed.
            /// </summary>
            public readonly List<MediaCatalogueItem> Items = new List<MediaCatalogueItem>();

            /// <summary>
            /// The site's <c>mtime</c> for every publisher and title folder, by path.
            /// </summary>
            public readonly Dictionary<string, long> FolderTimes = new Dictionary<string, long>(StringComparer.Ordinal);

            /// <summary>
            /// When the index was built or last compared with the site.
            /// </summary>
            public DateTime CheckedAtUtc;
        }
    }
}
