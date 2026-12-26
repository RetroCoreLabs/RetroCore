//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// The Complete BBC Micro Games Archive at bbcmicro.co.uk: web pages only, no API, read by
    /// scraping its search page.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Verified by hand on 2026-10-31. <c>GET index.php</c> with the fields <c>search=words</c> and <c>page=N</c> answers an HTML
    /// page of game cards. Each card is one <c>div class="thumbnail text-center"</c> holding, in
    /// this order: a screenshot link <c>game.php?id=N</c> with its <c>img src</c>, the title in
    /// <c>span class="row-title"</c>, the publishers in <c>div class="row-pub"</c> (each a link
    /// <c>search=Name</c> with <c>on_P=on</c>), the year in <c>div class="row-dt"</c>, and a Download
    /// button whose <c>href</c> is the disc image, <c>gameimg/discs/N/Name.ssd</c> (a few are
    /// <c>.dsd</c>). The front page showed about 4600 games over 128 pages; a search for
    /// "elite" gave 11 cards on one page. The archive serves DFS disc images, not tapes, so
    /// every release here is a disk for the machine's floppy slot.
    /// </para>
    /// <para>
    /// This is a scrape of pages meant for a browser, so it breaks the day the site changes its
    /// markup; the parser is kept to the few markers above and a test runs it against a page
    /// recorded that day. One request per search page and one per download, no index and no
    /// crawl: the site asks named robots for a 30 second crawl delay, and this provider never
    /// walks it. There are no other BBC Micro sources with an API or a folder listing: the
    /// Internet Archive has no BBC library, and Stairway to Hell refused the request.
    /// </para>
    /// </remarks>
    public sealed class BbcMicroProvider : IMediaCatalogueProvider
    {
        /// <summary>
        /// The id the online sources name as <c>site</c>; the root is the site section, and
        /// the only one today is <c>games</c>.
        /// </summary>
        public const string Id = "bbcmicro";

        private const string BaseUrl = "https://www.bbcmicro.co.uk/";

        private const string SearchUrl = BaseUrl + "index.php";

        /// <summary>
        /// How many search pages one search may fetch at most, so a broad query does not become a crawl.
        /// </summary>
        private const int MaxPages = 3;

        private static readonly Regex s_card = new Regex("class=\"thumbnail text-center\"(.*?)</p>", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Regex s_id = new Regex("game\\.php\\?id=(\\d+)", RegexOptions.CultureInvariant);

        private static readonly Regex s_screenshot = new Regex("<img src=\"([^\"]+)\"", RegexOptions.CultureInvariant);

        private static readonly Regex s_title = new Regex("<span class=\"row-title\"><a href=\"game\\.php\\?id=\\d+\">([^<]*)</a>", RegexOptions.CultureInvariant);

        private static readonly Regex s_publisher = new Regex("<div class=\"row-pub\">(.*?)</div>", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Regex s_link = new Regex("<a href=\"[^\"]*\">([^<]*)</a>", RegexOptions.CultureInvariant);

        private static readonly Regex s_year = new Regex("<div class=\"row-dt\"><a href=\"[^\"]*\">(\\d{4})</a>", RegexOptions.CultureInvariant);

        private static readonly Regex s_download = new Regex("<a href=\"(gameimg/[^\"]+)\"[^>]*>Download</a>", RegexOptions.CultureInvariant);

        private static readonly Regex s_page = new Regex("[?&]page=(\\d+)\"", RegexOptions.CultureInvariant);

        private readonly IMediaCatalogueTransport _transport;

        /// <summary>
        /// Creates the provider.
        /// </summary>
        /// <param name="transport">The HTTP seam.</param>
        public BbcMicroProvider(IMediaCatalogueTransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <inheritdoc />
        public string SiteId => Id;

        /// <inheritdoc />
        public string DisplayName => "Complete BBC Micro Games Archive";

        /// <inheritdoc />
        public string HomePage => BaseUrl;

        /// <inheritdoc />
        public MediaCatalogueCapabilities Capabilities => MediaCatalogueCapabilities.Search | MediaCatalogueCapabilities.Pictures;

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
        /// <exception cref="NotSupportedException">Always: the site has no folder tree.</exception>
        public MediaCatalogueFolder Browse(string root, string path)
        {
            throw new NotSupportedException("bbcmicro.co.uk has no folder tree to browse; search it instead.");
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] Search(string root, MediaCatalogueQuery query, MediaCatalogueProgress? progress)
        {
            if (query == null)
            {
                throw new ArgumentNullException(nameof(query));
            }
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();
            int page = 1;
            while (page <= MaxPages)
            {
                progress?.Invoke("Searching bbcmicro.co.uk, page " + page.ToString(CultureInfo.InvariantCulture), page, 0);
                string html = _transport.GetText(BuildSearchUrl(query, page));
                int before = items.Count;
                ParseCards(root, html, items);
                bool full = query.MaxResults > 0 && items.Count >= query.MaxResults;
                if (full || items.Count == before || !HasPage(html, page + 1))
                {
                    break;
                }
                page++;
            }
            if (query.MaxResults > 0 && items.Count > query.MaxResults)
            {
                items.RemoveRange(query.MaxResults, items.Count - query.MaxResults);
            }
            return items.ToArray();
        }

        /// <inheritdoc />
        public MediaCatalogueRelease ResolveFiles(MediaCatalogueItem item)
        {
            if (item == null)
            {
                throw new ArgumentNullException(nameof(item));
            }
            // Every card carries its one disc image and its screenshot, so the release is known
            // from the search page and this costs no request.
            MediaCatalogueFile[] files = item.SingleFile != null ? new[] { item.SingleFile } : Array.Empty<MediaCatalogueFile>();
            MediaCatalogueFile[] pictures = item.Cover != null ? new[] { item.Cover } : Array.Empty<MediaCatalogueFile>();
            return new MediaCatalogueRelease(item, files, pictures);
        }

        /// <inheritdoc />
        public void Download(MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            // No checksum on this site, so the shared step only does the side-file rename.
            ProviderDownload.ToFile(_transport, file, destinationPath, progress);
        }

        /// <inheritdoc />
        public void InvalidateIndex(string root)
        {
            // Nothing is cached: each search is a live page.
        }

        /// <inheritdoc />
        public void BuildIndex(string root, MediaCatalogueProgress? progress, MediaCatalogueItemsAvailable? partial)
        {
            // Nothing to build: every search is a live page.
        }

        /// <inheritdoc />
        public MediaCatalogueItem[] UntypedItems(string root)
        {
            return Array.Empty<MediaCatalogueItem>();
        }

        /// <inheritdoc />
        public void RecordExtensions(MediaCatalogueItem item, string[] extensions)
        {
            // Every card names its disc image, so a release is typed the moment it is listed.
        }

        /// <inheritdoc />
        public int CheckForUpdates(string root, bool deep, MediaCatalogueProgress? progress)
        {
            return 0;
        }

        /// <inheritdoc />
        public DateTime? IndexCheckedAtUtc(string root)
        {
            return null;
        }

        /// <summary>
        /// The search page URL for a query and page number.
        /// </summary>
        /// <param name="query">The words; joined by spaces the site reads as "all of these".</param>
        /// <param name="page">The 1-based page.</param>
        /// <returns>The URL.</returns>
        public static string BuildSearchUrl(MediaCatalogueQuery query, int page)
        {
            StringBuilder words = new StringBuilder();
            for (int i = 0; i < query.Words.Length; i++)
            {
                if (i > 0)
                {
                    words.Append(' ');
                }
                words.Append(query.Words[i]);
            }
            return SearchUrl + "?search=" + Uri.EscapeDataString(words.ToString()) + "&page=" + page.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Reads every game card on a search page into releases. Each release is one disc image,
        /// typed from the download link's extension; the screenshot path rides in the flags field
        /// so <see cref="ResolveFiles"/> can offer it without another request.
        /// </summary>
        /// <param name="root">The machine's declared root.</param>
        /// <param name="html">The page.</param>
        /// <param name="items">Where the releases are added.</param>
        public static void ParseCards(string root, string html, List<MediaCatalogueItem> items)
        {
            if (html == null)
            {
                throw new ArgumentNullException(nameof(html));
            }
            Match card = s_card.Match(html);
            while (card.Success)
            {
                string body = card.Groups[1].Value;
                Match id = s_id.Match(body);
                Match download = s_download.Match(body);
                if (id.Success && download.Success)
                {
                    string title = Clean(s_title.Match(body).Groups[1].Value);
                    string publisher = FirstPublisher(body);
                    Match year = s_year.Match(body);
                    string path = download.Groups[1].Value;
                    string name = path.Substring(path.LastIndexOf('/') + 1);
                    MediaCatalogueFile disc = new MediaCatalogueFile(Id, path, name, -1, null, BaseUrl + path);
                    string screenshot = s_screenshot.Match(body).Groups[1].Value;
                    MediaCatalogueFile? cover = null;
                    if (screenshot.Length > 0)
                    {
                        cover = new MediaCatalogueFile(Id, screenshot, screenshot.Substring(screenshot.LastIndexOf('/') + 1), -1, null, BaseUrl + screenshot);
                    }
                    items.Add(new MediaCatalogueItem(Id, root, id.Groups[1].Value, title.Length > 0 ? title : name, publisher,
                        year.Success ? int.Parse(year.Groups[1].Value, CultureInfo.InvariantCulture) : 0,
                        string.Empty, disc, new[] { disc.Extension }, cover));
                }
                card = card.NextMatch();
            }
        }

        private static bool HasPage(string html, int page)
        {
            Match m = s_page.Match(html);
            while (m.Success)
            {
                if (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) == page)
                {
                    return true;
                }
                m = m.NextMatch();
            }
            return false;
        }

        private static string FirstPublisher(string body)
        {
            Match pub = s_publisher.Match(body);
            if (!pub.Success)
            {
                return string.Empty;
            }
            Match link = s_link.Match(pub.Groups[1].Value);
            return link.Success ? Clean(link.Groups[1].Value) : string.Empty;
        }

        private static string Clean(string text)
        {
            return WebUtility.HtmlDecode(text ?? string.Empty).Trim();
        }
    }
}
