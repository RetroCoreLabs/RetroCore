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

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// A whole-site archive the user downloaded and imported: its files unpacked on this
    /// computer and its releases listed from the file the import wrote, with no network at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The root is the archive's folder name under <c>Media/Archives</c> in the RetroCore root
    /// (<see cref="MediaArchiveImport.ArchivesFolder"/>), or a full folder path. The folder holds
    /// the unpacked files and <see cref="MediaArchiveImport.IndexFileName"/>, written by
    /// <see cref="MediaArchiveImport.Import"/>; this provider only reads it. A "download" copies
    /// the file out of the folder into the machine's downloads, as for any other site, so a
    /// writable disk never changes the imported copy.
    /// </para>
    /// <para>
    /// Forgetting the index (the Online tab's refresh) forgets the copy in memory only: the
    /// list belongs to the import, not to the cache, and is read again from the folder.
    /// </para>
    /// </remarks>
    public sealed class ArchiveFolderProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>.
        /// </summary>
        public const string Id = "archive";

        private const int CopyBufferBytes = 64 * 1024;

        private const string PartialSuffix = ".part";

        private readonly object _lock = new object();

        private readonly Dictionary<string, List<MediaCatalogueItem>> _indexes = new Dictionary<string, List<MediaCatalogueItem>>(StringComparer.Ordinal);

        private readonly Dictionary<string, DateTime> _importedAt = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        /// <summary>
        /// Creates the provider.
        /// </summary>
        public ArchiveFolderProvider()
        {
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "Downloaded archive";

        /// <inheritdoc />
        /// <remarks>
        /// A shape, not one site: each root is a folder on this computer.
        /// </remarks>
        public string HomePage => string.Empty;

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities =>
            MediaCatalogueCapabilities.Browse | MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Indexed;

        /// <summary>
        /// The folder a root names: a full path as it is, else a folder under <see cref="MediaArchiveImport.ArchivesFolder"/>.
        /// </summary>
        /// <param name="root">
        /// The source's root.
        /// </param>
        /// <returns>
        /// The absolute folder path.
        /// </returns>
        public static string FolderOf(string root)
        {
            if (string.IsNullOrEmpty(root))
            {
                throw new ArgumentNullException(nameof(root));
            }
            return Path.IsPathRooted(root) ? Path.GetFullPath(root) : Path.GetFullPath(Path.Combine(MediaArchiveImport.ArchivesFolder(), root));
        }

        /// <summary>
        /// Writes the releases of an unpacked archive into its folder.
        /// </summary>
        /// <param name="folder">
        /// The folder the archive was unpacked into.
        /// </param>
        /// <param name="archiveName">
        /// The zip's file name, kept so the user can see where the list came from.
        /// </param>
        /// <param name="tableMember">
        /// The member the releases were read from, or empty.
        /// </param>
        /// <param name="items">
        /// The releases.
        /// </param>
        /// <param name="importedAtUtc">
        /// When the import ran.
        /// </param>
        public static void WriteIndex(string folder, string archiveName, string tableMember, List<MediaCatalogueItem> items, DateTime importedAtUtc)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, MediaArchiveImport.IndexFileName);
            string part = path + PartialSuffix;
            using (FileStream stream = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("site", Id);
                w.WriteString("archive", archiveName ?? string.Empty);
                w.WriteString("table", tableMember ?? string.Empty);
                w.WriteString("importedAtUtc", importedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                w.WriteStartArray("items");
                for (int i = 0; i < items.Count; i++)
                {
                    MediaCatalogueItem it = items[i];
                    w.WriteStartObject();
                    w.WriteString("path", it.Path);
                    w.WriteString("title", it.Title);
                    w.WriteString("publisher", it.Publisher);
                    w.WriteNumber("year", it.Year);
                    w.WriteString("flags", it.Flags);
                    w.WriteString("genre", it.Category);
                    w.WriteNumber("size", it.SingleFile != null ? it.SingleFile.SizeBytes : -1);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            File.Move(part, path, overwrite: true);
        }

        /// <summary>
        /// Makes one release of an unpacked archive: a single file, typed by its extension, its
        /// genre as the category the filter bar offers.
        /// </summary>
        /// <param name="root">
        /// The source's root.
        /// </param>
        /// <param name="folder">
        /// The folder the root names.
        /// </param>
        /// <param name="path">
        /// The file's path inside the archive, with forward slashes.
        /// </param>
        /// <param name="size">
        /// The file's size in bytes.
        /// </param>
        /// <param name="title">
        /// The title.
        /// </param>
        /// <param name="publisher">
        /// The publisher, or empty.
        /// </param>
        /// <param name="year">
        /// The year, or 0.
        /// </param>
        /// <param name="flags">
        /// The flags read from a file name, or empty.
        /// </param>
        /// <param name="genre">
        /// The genre, or empty.
        /// </param>
        /// <returns>
        /// The release.
        /// </returns>
        public static MediaCatalogueItem MakeItem(string root, string folder, string path, long size, string title, string publisher, int year, string flags, string genre)
        {
            string name = MediaIndexFile.LastSegment(path);
            string local = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            MediaCatalogueFile file = new MediaCatalogueFile(Id, path, name, size, null, new Uri(local).AbsoluteUri);
            MediaReleaseDetails details = genre.Length > 0
                ? new MediaReleaseDetails(string.Empty, string.Empty, string.Empty, null, new[] { genre })
                : MediaReleaseDetails.None;
            return new MediaCatalogueItem(Id, root, path, title, publisher, year, flags, file,
                new[] { MediaArchiveExtractor.MediaExtensionOf(name) }, null, genre, details);
        }

        /// <inheritdoc />
        public void UseParameters(string root, IReadOnlyDictionary<string, string> parameters)
        {
            if (parameters != null && parameters.Count > 0)
            {
                IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
                e.MoveNext();
                throw new ArgumentException("A downloaded archive takes no settings; \"" + e.Current.Key + "\" is not one.", nameof(parameters));
            }
        }

        /// <inheritdoc />
        public MediaCatalogueFolder Browse(string root, string path)
        {
            List<MediaCatalogueItem> items = Load(root);
            string folder = string.IsNullOrEmpty(path) || path == root ? string.Empty : (path.EndsWith("/", StringComparison.Ordinal) ? path : path + "/");
            List<MediaCatalogueItem> folders = new List<MediaCatalogueItem>();
            List<MediaCatalogueFile> files = new List<MediaCatalogueFile>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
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
                    // A disk with several games is several releases, and one file here.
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
            return new MediaCatalogueFolder(folder, folders.ToArray(), files.ToArray());
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            List<MediaCatalogueItem> items = Load(root);
            List<MediaCatalogueItem> hits = new List<MediaCatalogueItem>();
            int limit = query.MaxResults > 0 ? query.MaxResults : int.MaxValue;
            for (int i = 0; i < items.Count && hits.Count < limit; i++)
            {
                if (FolderIndexProvider.Matches(items[i], query.Words))
                {
                    hits.Add(items[i]);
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
        /// <remarks>
        /// Copies the file out of the archive's folder, through a <c>.part</c> file like a real
        /// download. The file's folder is found from the address the release carries.
        /// </remarks>
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            if (file == null)
            {
                throw new ArgumentNullException(nameof(file));
            }
            string source = new Uri(file.DownloadUrl).LocalPath;
            if (!File.Exists(source))
            {
                throw new FileNotFoundException("The imported archive no longer has " + file.FileName + ". Import the downloaded zip again in the Sites window.", source);
            }
            string? dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string part = destinationPath + PartialSuffix;
            long total = new FileInfo(source).Length;
            using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferBytes))
            using (FileStream output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferBytes))
            {
                input.CopyTo(output, CopyBufferBytes);
            }
            File.Move(part, destinationPath, overwrite: true);
            progress?.Invoke("Copied from the archive", total, total);
        }

        /// <inheritdoc />
        public void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            List<MediaCatalogueItem> items = Load(root);
            partial?.Invoke(items.ToArray());
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
            // Only the copy in memory: the list on disk is the import itself, not a cache.
            lock (_lock)
            {
                _indexes.Remove(root);
                _importedAt.Remove(root);
            }
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] UntypedItems(string root)
        {
            // Every release is one file, typed by its extension.
            return Array.Empty<MediaCatalogueItem>();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
            // Nothing to record: see UntypedItems.
        }

        /// <inheritdoc />
        /// <remarks>
        /// The archive changes only when the user imports a newer zip; this reads the folder's
        /// list again and counts what changed.
        /// </remarks>
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            List<MediaCatalogueItem> old = Load(root);
            InvalidateIndex(root);
            List<MediaCatalogueItem> fresh = Load(root);
            return FolderIndexProvider.CountDifferences(old, fresh);
        }

        /// <inheritdoc />
        /// <remarks>
        /// The time of the import.
        /// </remarks>
        public DateTime? IndexCheckedAtUtc(string root)
        {
            lock (_lock)
            {
                if (_importedAt.TryGetValue(root, out DateTime when))
                {
                    return when;
                }
            }
            try
            {
                Load(root);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException)
            {
                // No list on disk: never checked. Search and Browse say why.
                return null;
            }
            lock (_lock)
            {
                return _importedAt.TryGetValue(root, out DateTime when) ? when : null;
            }
        }

        private List<MediaCatalogueItem> Load(string root)
        {
            lock (_lock)
            {
                if (_indexes.TryGetValue(root, out List<MediaCatalogueItem>? cached))
                {
                    return cached;
                }
            }
            string folder = FolderOf(root);
            string path = Path.Combine(folder, MediaArchiveImport.IndexFileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("The downloaded archive " + root + " has no list at " + path + ". Import the zip again in the Sites window.", path);
            }
            List<MediaCatalogueItem> items;
            DateTime importedAt;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
                JsonElement top = doc.RootElement;
                string? stamp = GetString(top, "importedAtUtc");
                if (stamp == null || !DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out importedAt))
                {
                    importedAt = File.GetLastWriteTimeUtc(path);
                }
                if (!top.TryGetProperty("items", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidDataException("The list " + path + " has no items. Import the zip again in the Sites window.");
                }
                items = new List<MediaCatalogueItem>(arr.GetArrayLength());
                JsonElement.ArrayEnumerator e = arr.EnumerateArray();
                while (e.MoveNext())
                {
                    JsonElement it = e.Current;
                    string itemPath = GetString(it, "path") ?? string.Empty;
                    if (itemPath.Length == 0)
                    {
                        continue;
                    }
                    items.Add(MakeItem(root, folder, itemPath,
                        it.TryGetProperty("size", out JsonElement size) && size.ValueKind == JsonValueKind.Number ? size.GetInt64() : -1,
                        GetString(it, "title") ?? MediaIndexFile.LastSegment(itemPath),
                        GetString(it, "publisher") ?? string.Empty,
                        it.TryGetProperty("year", out JsonElement year) && year.ValueKind == JsonValueKind.Number ? year.GetInt32() : 0,
                        GetString(it, "flags") ?? string.Empty,
                        GetString(it, "genre") ?? string.Empty));
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The list " + path + " is damaged (" + ex.Message + "). Import the zip again in the Sites window.", ex);
            }
            lock (_lock)
            {
                _indexes[root] = items;
                _importedAt[root] = importedAt;
            }
            return items;
        }

        private static string? GetString(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
    }
}
