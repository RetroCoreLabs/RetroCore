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

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// One setting a site shape takes, with the words the Sites window shows for it.
    /// </summary>
    public sealed class MediaSiteParameter
    {
        /// <summary>
        /// Creates a setting.
        /// </summary>
        /// <param name="name">
        /// The name in the sources file's <c>params</c>.
        /// </param>
        /// <param name="label">
        /// A short label.
        /// </param>
        /// <param name="help">
        /// What it does and what goes in it, in plain words.
        /// </param>
        public MediaSiteParameter(string name, string label, string help)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Label = label ?? throw new ArgumentNullException(nameof(label));
            Help = help ?? throw new ArgumentNullException(nameof(help));
        }

        /// <summary>
        /// The name in the sources file's <c>params</c>.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// A short label.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// What it does and what goes in it.
        /// </summary>
        public string Help { get; }
    }

    /// <summary>
    /// What the finder made of an address, or of a shape with its settings: the shape, the root,
    /// the settings, the layout in plain words and the first releases.
    /// </summary>
    public sealed class MediaSiteProbe
    {
        /// <summary>
        /// Creates a result.
        /// </summary>
        /// <param name="siteId">
        /// The shape's id, empty when none fits.
        /// </param>
        /// <param name="root">
        /// The root for that shape.
        /// </param>
        /// <param name="parameters">
        /// The settings to save with it; only what cannot be found again from the page.
        /// </param>
        /// <param name="explanation">
        /// How the site is read, or why nothing fits, in plain words.
        /// </param>
        /// <param name="sample">
        /// The first releases found.
        /// </param>
        /// <param name="count">
        /// How many releases the look found, or -1 when the look shows only a part (a first folder, a first search page).
        /// </param>
        /// <param name="error">
        /// What failed, else empty.
        /// </param>
        public MediaSiteProbe(string siteId, string root, IReadOnlyDictionary<string, string> parameters, string explanation, MediaCatalogueItem[] sample, int count, string error)
        {
            SiteId = siteId ?? string.Empty;
            Root = root ?? string.Empty;
            Parameters = parameters ?? new Dictionary<string, string>();
            Explanation = explanation ?? string.Empty;
            Sample = sample ?? Array.Empty<MediaCatalogueItem>();
            Count = count;
            Error = error ?? string.Empty;
        }

        /// <summary>
        /// The shape's id, empty when none fits.
        /// </summary>
        public string SiteId { get; }

        /// <summary>
        /// The root for that shape.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// The settings to save with it.
        /// </summary>
        public IReadOnlyDictionary<string, string> Parameters { get; }

        /// <summary>
        /// How the site is read, or why nothing fits.
        /// </summary>
        public string Explanation { get; }

        /// <summary>
        /// The first releases found.
        /// </summary>
        public MediaCatalogueItem[] Sample { get; }

        /// <summary>
        /// How many releases the look found, or -1 when it shows only a part.
        /// </summary>
        public int Count { get; }

        /// <summary>
        /// What failed, else empty.
        /// </summary>
        public string Error { get; }

        /// <summary>
        /// True when a shape fits and the look found at least one release.
        /// </summary>
        public bool Found => SiteId.Length > 0 && Error.Length == 0 && Sample.Length > 0;
    }

    /// <summary>
    /// Works out how to read a site from an address the user pasted, and shows the first releases,
    /// so a site can be added to a machine without knowing the shapes or their settings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The steps, in order:
    ///  - an Internet Archive <c>details</c> page is that collection;
    ///  - otherwise the address is read once. A web folder listing (most links are files and
    ///    folders of the same folder) is a folder index; a page that links media files is a list
    ///    page; a text file whose rows name media files is a list page in CSV; a text file of
    ///    paths is a folder index read from that index.
    /// When two readings fit, the one with more media files wins, and a folder listing with
    /// folders under it wins over a page of the same files, because only it can be walked.
    /// </para>
    /// <para>
    /// Every look runs on providers of its own, with a cache folder of its own that is deleted
    /// afterwards, so a look never changes the program's providers or writes to the user's
    /// cache. The transport is the program's, so robots.txt is obeyed for the look too.
    /// </para>
    /// </remarks>
    public sealed class MediaSiteFinder
    {
        private static readonly MediaSiteParameter[] s_none = Array.Empty<MediaSiteParameter>();

        private static readonly MediaSiteParameter[] s_folderIndex =
        {
            new MediaSiteParameter(FolderIndexProvider.IndexParameter, "Index file", "The address of a text file that lists every file on the site; read once instead of walking the folders."),
            new MediaSiteParameter(FolderIndexProvider.WalkParameter, "Walk", "no stops the folders being walked; then only browsing works. Leave empty to walk."),
            new MediaSiteParameter(FolderIndexProvider.ExtensionsParameter, "Extensions", "The only file types kept, comma separated, such as dsk,woz. Empty keeps every media file."),
            new MediaSiteParameter(FolderIndexProvider.PauseParameter, "Pause", "Seconds between two folder pages, when the site asks for one."),
        };

        private static readonly MediaSiteParameter[] s_listPage =
        {
            new MediaSiteParameter(ListPageSettings.LayoutParameter, "Layout", "links for an HTML page, csv for rows of text. Empty: found from the page."),
            new MediaSiteParameter(ListPageSettings.BaseParameter, "Files are under", "The address the paths in the list start from. Empty: the list's own folder."),
            new MediaSiteParameter(ListPageSettings.PagesParameter, "More lists", "Further list files with the same layout, comma separated, beside the first one, such as b.csv,c.csv."),
            new MediaSiteParameter(ListPageSettings.SeparatorParameter, "Separator", "What splits a CSV row: ; , | or tab. Empty: found from the rows."),
            new MediaSiteParameter(ListPageSettings.PathParameter, "File column", "The CSV column holding the file's path, counted from 1. Empty: found from the rows."),
            new MediaSiteParameter(ListPageSettings.TitleParameter, "Title column", "The CSV column holding the name to show. Empty: found from the rows."),
            new MediaSiteParameter(ListPageSettings.GroupParameter, "Group column", "A CSV column shown as the publisher, such as a menu disk series. Empty: none."),
            new MediaSiteParameter(ListPageSettings.ExtensionsParameter, "Extensions", "The only file types kept, comma separated. Empty keeps every media file."),
            new MediaSiteParameter(ListPageSettings.PauseParameter, "Pause", "Seconds between two list files."),
        };

        private static readonly MediaSiteParameter[] s_demozoo =
        {
            new MediaSiteParameter(DemozooProvider.ApiKeyParameter, "API key", "Your own Demozoo key; Demozoo needs one from 1 November 2026. Make it under your Demozoo account."),
        };

        private readonly IMediaCatalogueTransport _transport;

        /// <summary>
        /// The most releases a look gives back.
        /// </summary>
        public const int SampleSize = 20;

        /// <summary>
        /// Creates the finder.
        /// </summary>
        /// <param name="transport">
        /// The program's transport, so robots.txt is obeyed.
        /// </param>
        public MediaSiteFinder(IMediaCatalogueTransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// The settings a shape takes, for the Sites window.
        /// </summary>
        /// <param name="siteId">
        /// The shape's id.
        /// </param>
        /// <returns>
        /// The settings, empty for a shape that takes none.
        /// </returns>
        public static MediaSiteParameter[] ParametersOf(string siteId)
        {
            if (string.Equals(siteId, FolderIndexProvider.Id, StringComparison.OrdinalIgnoreCase))
            {
                return s_folderIndex;
            }
            if (string.Equals(siteId, ListPageProvider.Id, StringComparison.OrdinalIgnoreCase))
            {
                return s_listPage;
            }
            if (string.Equals(siteId, DemozooProvider.Id, StringComparison.OrdinalIgnoreCase))
            {
                return s_demozoo;
            }
            return s_none;
        }

        /// <summary>
        /// Puts settings to their shape without reading anything, so a bad one is said when the
        /// user adds the site and not at the next search.
        /// </summary>
        /// <param name="siteId">
        /// The shape's id.
        /// </param>
        /// <param name="root">
        /// The root.
        /// </param>
        /// <param name="parameters">
        /// The settings as typed.
        /// </param>
        /// <returns>
        /// Why the shape refuses them, or null when it takes them.
        /// </returns>
        public static string? CheckSettings(string siteId, string root, IReadOnlyDictionary<string, string> parameters)
        {
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(new RefusingTransport(), Path.GetTempPath());
            IMediaCatalogueProvider? provider = registry.Find(siteId);
            if (provider == null)
            {
                return "No shape is called " + siteId + ".";
            }
            try
            {
                provider.UseParameters(root, Copy(parameters));
                return null;
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// Works out the shape, root and settings for an address, and the first releases.
        /// </summary>
        /// <param name="address">
        /// What the user pasted: a web address.
        /// </param>
        /// <returns>
        /// The result; <see cref="MediaSiteProbe.Found"/> false with the reason when nothing fits.
        /// </returns>
        public MediaSiteProbe Find(string address)
        {
            string url = (address ?? string.Empty).Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return Nothing(string.Empty, "Paste a web address that starts with http:// or https://.");
            }
            string? collection = ArchiveCollectionOf(uri);
            if (collection != null)
            {
                MediaSiteProbe archive = Preview(InternetArchiveProvider.Id, "collection:" + collection, new Dictionary<string, string>());
                return new MediaSiteProbe(archive.SiteId, archive.Root, archive.Parameters,
                    "An Internet Archive collection, searched through the archive's own search. " + archive.Explanation, archive.Sample, archive.Count, archive.Error);
            }
            string text;
            try
            {
                text = _transport.GetText(uri.AbsoluteUri);
            }
            catch (Exception ex)
            {
                return Nothing(ex.Message, "The address could not be read.");
            }
            return Classify(uri, text);
        }

        /// <summary>
        /// Shows what a shape with these settings finds, without changing the program's providers.
        /// </summary>
        /// <param name="siteId">
        /// The shape's id.
        /// </param>
        /// <param name="root">
        /// The root.
        /// </param>
        /// <param name="parameters">
        /// The settings as typed.
        /// </param>
        /// <returns>
        /// The first releases and how they were read, or what failed.
        /// </returns>
        public MediaSiteProbe Preview(string siteId, string root, IReadOnlyDictionary<string, string> parameters)
        {
            if (string.IsNullOrWhiteSpace(siteId) || string.IsNullOrWhiteSpace(root))
            {
                return Nothing(string.Empty, "Pick a shape and give a root first.");
            }
            Dictionary<string, string> given = Copy(parameters);
            if (string.Equals(siteId, ListPageProvider.Id, StringComparison.OrdinalIgnoreCase))
            {
                return PreviewListPage(root.Trim(), given);
            }
            string cache = Path.Combine(Path.GetTempPath(), "RetroCoreSiteFinder", Guid.NewGuid().ToString("N"));
            try
            {
                MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, cache);
                IMediaCatalogueProvider? provider = registry.Find(siteId);
                if (provider == null)
                {
                    return Nothing("No shape is called " + siteId + ".", string.Empty);
                }
                provider.UseParameters(root.Trim(), given);
                if (provider is FolderIndexProvider folders)
                {
                    // A look reads the root folder only; the walk is for the real index.
                    MediaCatalogueFolder top = folders.Browse(root.Trim(), string.Empty);
                    MediaCatalogueItem[] files = new MediaCatalogueItem[Math.Min(SampleSize, top.Files.Length)];
                    for (int i = 0; i < files.Length; i++)
                    {
                        files[i] = FolderIndexProvider.MakeFileItem(root.Trim(), Uri.UnescapeDataString(top.Files[i].Path), top.Files[i].SizeBytes);
                    }
                    string words = "A web folder: " + Count(top.Files.Length, "media file") + " and " + Count(top.Folders.Length, "folder") + " at this address"
                        + (top.Folders.Length > 0 ? "; the folders are walked when the index is built" : string.Empty) + ".";
                    return new MediaSiteProbe(siteId, root.Trim(), given, words, files, -1, string.Empty);
                }
                MediaCatalogueItem[] hits = provider.Search(root.Trim(), new MediaCatalogueQuery(string.Empty, SampleSize), null);
                return new MediaSiteProbe(siteId, root.Trim(), given, "A first search found " + Count(hits.Length, "release") + ".", hits, -1, string.Empty);
            }
            catch (Exception ex)
            {
                return new MediaSiteProbe(siteId, root, given, string.Empty, Array.Empty<MediaCatalogueItem>(), 0, ex.Message);
            }
            finally
            {
                if (Directory.Exists(cache))
                {
                    Directory.Delete(cache, recursive: true);
                }
            }
        }

        private static string? ArchiveCollectionOf(Uri uri)
        {
            if (!string.Equals(uri.Host, "archive.org", StringComparison.OrdinalIgnoreCase) && !string.Equals(uri.Host, "www.archive.org", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            string[] parts = uri.AbsolutePath.Trim('/').Split('/');
            return parts.Length >= 2 && parts[0] == "details" && parts[1].Length > 0 ? Uri.UnescapeDataString(parts[1]) : null;
        }

        // Tries every reading of the text and keeps the one that finds the most.
        private MediaSiteProbe Classify(Uri uri, string text)
        {
            string url = uri.AbsoluteUri;
            MediaCatalogueItem[] listed = ListPageProvider.Parse(url, url, text, new ListPageSettings(), out ListPageSettings found);
            if (found.Layout == ListPageLayout.Links)
            {
                // A folder listing reads relative links of the folder itself; the address must name a folder.
                string folderUrl = uri.AbsolutePath.EndsWith("/", StringComparison.Ordinal) && uri.Query.Length == 0 ? url : string.Empty;
                MediaCatalogueFolder? folder = folderUrl.Length > 0 ? FolderIndexProvider.ParseFolderPage(folderUrl, string.Empty, text, null) : null;
                if (folder != null && (folder.Folders.Length > 0 || folder.Files.Length >= listed.Length) && folder.Folders.Length + folder.Files.Length > 0)
                {
                    MediaCatalogueItem[] files = new MediaCatalogueItem[Math.Min(SampleSize, folder.Files.Length)];
                    for (int i = 0; i < files.Length; i++)
                    {
                        files[i] = FolderIndexProvider.MakeFileItem(folderUrl, Uri.UnescapeDataString(folder.Files[i].Path), folder.Files[i].SizeBytes);
                    }
                    string words = "A web folder listing: " + Count(folder.Files.Length, "media file") + " and " + Count(folder.Folders.Length, "folder") + " here"
                        + (folder.Folders.Length > 0 ? "; the folders under it are walked when the index is built, one page a second" : string.Empty) + ".";
                    return new MediaSiteProbe(FolderIndexProvider.Id, folderUrl, new Dictionary<string, string>(), words, files, -1, string.Empty);
                }
                if (listed.Length == 0)
                {
                    return Nothing(string.Empty, "A web page, but it links no media files under " + ListPageProvider.BaseFor(url, found)
                        + ". Try the address of the page that lists the files, or of the folder that holds them.");
                }
                return ListResult(url, new Dictionary<string, string>(), found, listed,
                    "A page of links: every link to a media file under " + ListPageProvider.BaseFor(url, found) + " is one release.");
            }
            // Rows with no separator at all are a list of paths, which the folder index reads as the
            // site's index (it also knows bitsavers' date and time in front of each path).
            if (listed.Length > 0 && HasSeparator(text, found.Separator))
            {
                return ListResult(url, new Dictionary<string, string>(), found, listed,
                    "Rows of text split by " + SeparatorWords(found.Separator) + ": the file is in column " + found.PathColumn.ToString(CultureInfo.InvariantCulture)
                    + (found.TitleColumn > 0 ? ", the name in column " + found.TitleColumn.ToString(CultureInfo.InvariantCulture) : string.Empty)
                    + ". The paths are read from " + ListPageProvider.BaseFor(url, found) + "; if the files live elsewhere, set Files are under. "
                    + "Further list files (one per letter, say) go in More lists.");
            }
            // A text file of paths, one a line: the folder index reads it as the site's index.
            string indexFolder = url.Substring(0, url.LastIndexOf('/') + 1);
            try
            {
                MediaCatalogueItem[] paths = FolderIndexProvider.ParseTextIndex(indexFolder, url, text, null);
                if (paths.Length > 0)
                {
                    Dictionary<string, string> p = new Dictionary<string, string> { { FolderIndexProvider.IndexParameter, url } };
                    MediaCatalogueItem[] sample = new MediaCatalogueItem[Math.Min(SampleSize, paths.Length)];
                    Array.Copy(paths, sample, sample.Length);
                    return new MediaSiteProbe(FolderIndexProvider.Id, indexFolder, p,
                        "A text index of the site's files: " + Count(paths.Length, "media file") + " under " + indexFolder + ", read in one request. "
                        + "To keep only one branch, make the root that branch's folder.", sample, paths.Length, string.Empty);
                }
            }
            catch (ArgumentException)
            {
                // Not an index of this folder; nothing else to try.
            }
            return Nothing(string.Empty, "The address answered, but nothing in it names a media file, as links, as rows or as paths.");
        }

        private MediaSiteProbe PreviewListPage(string root, Dictionary<string, string> given)
        {
            ListPageSettings declared;
            try
            {
                declared = ListPageSettings.FromParameters(root, given);
            }
            catch (ArgumentException ex)
            {
                return new MediaSiteProbe(ListPageProvider.Id, root, given, string.Empty, Array.Empty<MediaCatalogueItem>(), 0, ex.Message);
            }
            string text;
            try
            {
                text = _transport.GetText(root);
            }
            catch (Exception ex)
            {
                return new MediaSiteProbe(ListPageProvider.Id, root, given, string.Empty, Array.Empty<MediaCatalogueItem>(), 0, ex.Message);
            }
            MediaCatalogueItem[] items = ListPageProvider.Parse(root, root, text, declared, out ListPageSettings used);
            string more = declared.MorePages.Length > 0 ? " The " + Count(declared.MorePages.Length, "further list") + " are read when the index is built." : string.Empty;
            return ListResult(root, given, used, items, "Read as " + used.Describe() + "." + more);
        }

        private static MediaSiteProbe ListResult(string root, Dictionary<string, string> given, ListPageSettings used, MediaCatalogueItem[] items, string words)
        {
            MediaCatalogueItem[] sample = new MediaCatalogueItem[Math.Min(SampleSize, items.Length)];
            Array.Copy(items, sample, sample.Length);
            return new MediaSiteProbe(ListPageProvider.Id, root, given, words + " " + Count(items.Length, "release") + " on this list.", sample, items.Length, string.Empty);
        }

        private static MediaSiteProbe Nothing(string error, string words)
        {
            return new MediaSiteProbe(string.Empty, string.Empty, new Dictionary<string, string>(), words, Array.Empty<MediaCatalogueItem>(), 0, error);
        }

        private static Dictionary<string, string> Copy(IReadOnlyDictionary<string, string>? parameters)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (parameters == null)
            {
                return map;
            }
            IEnumerator<KeyValuePair<string, string>> e = parameters.GetEnumerator();
            while (e.MoveNext())
            {
                string value = (e.Current.Value ?? string.Empty).Trim();
                if (value.Length > 0)
                {
                    map[e.Current.Key] = value;
                }
            }
            return map;
        }

        private static bool HasSeparator(string text, char separator)
        {
            int end = text.IndexOf('\n');
            string first = end < 0 ? text : text.Substring(0, end);
            return ListPageProvider.SplitCsvRow(first.TrimEnd('\r'), separator).Length > 1;
        }

        private static string SeparatorWords(char separator)
        {
            switch (separator)
            {
                case '\t': return "tabs";
                case ';': return "semicolons";
                case ',': return "commas";
                case '|': return "bars";
                default: return "\"" + separator + "\"";
            }
        }

        private static string Count(int n, string thing)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(n.ToString("N0", CultureInfo.InvariantCulture)).Append(' ').Append(thing);
            if (n != 1)
            {
                sb.Append(thing.EndsWith("s", StringComparison.Ordinal) ? "es" : "s");
            }
            return sb.ToString();
        }

        /// <summary>
        /// A transport for checking settings only: any request is an error, so nothing is fetched.
        /// </summary>
        private sealed class RefusingTransport : IMediaCatalogueTransport
        {
            public string GetText(string url)
            {
                throw new InvalidOperationException("Checking settings fetches nothing: " + url);
            }

            public string PostFormText(string url, string formBody, string accept)
            {
                throw new InvalidOperationException("Checking settings fetches nothing: " + url);
            }

            public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
            {
                throw new InvalidOperationException("Checking settings fetches nothing: " + url);
            }
        }
    }
}
