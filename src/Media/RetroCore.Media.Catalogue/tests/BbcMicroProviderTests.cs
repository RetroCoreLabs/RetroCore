//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The bbcmicro.co.uk scraper, run against the search page for "elite" recorded on
    /// 2026-10-31. The site has no API, so this page is the only contract there is; when the
    /// site changes its markup, this test is what says so.
    /// </summary>
    [TestFixture]
    public sealed class BbcMicroProviderTests
    {
        private const string Root = "games";

        [Test]
        public void SearchUrl_IsTheSitesSearchPage()
        {
            Assert.That(BbcMicroProvider.BuildSearchUrl(new MediaCatalogueQuery("elite", 0), 1),
                Is.EqualTo("https://www.bbcmicro.co.uk/index.php?search=elite&page=1"));
            Assert.That(BbcMicroProvider.BuildSearchUrl(new MediaCatalogueQuery("repton 3", 0), 2),
                Is.EqualTo("https://www.bbcmicro.co.uk/index.php?search=repton%203&page=2"));
        }

        [Test]
        public void ParseCards_ReadsEveryGameCard_TypedAsADiscWithItsScreenshot()
        {
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();

            BbcMicroProvider.ParseCards(Root, Fixture("bbcmicro-search-elite.html"), items);

            Assert.That(items.Count, Is.EqualTo(11), "eleven games matched 'elite' on 2026-10-31");
            MediaCatalogueItem eliteA = items[0];
            Assert.That(eliteA.Path, Is.EqualTo("2803"), "the site's game id");
            Assert.That(eliteA.Title, Is.EqualTo("Elite-A"));
            Assert.That(eliteA.Publisher, Is.EqualTo("Self-published"), "the first of two publishers");
            Assert.That(eliteA.Year, Is.EqualTo(1997));
            Assert.That(eliteA.Flags, Is.EqualTo(string.Empty));
            Assert.That(eliteA.IsSingleFile, Is.True, "the card names the one disc image");
            Assert.That(eliteA.SingleFile!.FileName, Is.EqualTo("Disc999-EliteA.ssd"));
            Assert.That(eliteA.SingleFile.DownloadUrl, Is.EqualTo("https://www.bbcmicro.co.uk/gameimg/discs/2803/Disc999-EliteA.ssd"));
            Assert.That(eliteA.KnownExtensions, Is.EqualTo(new[] { "ssd" }), "typed from the search page, no extra request");
            Assert.That(eliteA.Cover, Is.Not.Null);
            Assert.That(eliteA.Cover!.DownloadUrl, Is.EqualTo("https://www.bbcmicro.co.uk/gameimg/screenshots/2803/Disc999-EliteA.jpg"));

            MediaCatalogueItem commando = items[1];
            Assert.That(commando.Title, Is.EqualTo("Commando"));
            Assert.That(commando.Publisher, Is.EqualTo("Elite"));
            Assert.That(commando.Year, Is.EqualTo(1988));
        }

        [Test]
        public void Search_FetchesOnePage_WhenTheSiteShowsNoSecondPage_AndResolveFilesCostsNothing()
        {
            FakeTransport transport = new FakeTransport();
            MediaCatalogueQuery query = new MediaCatalogueQuery("elite", 0);
            transport.OnGet(BbcMicroProvider.BuildSearchUrl(query, 1), Encoding.UTF8.GetBytes(Fixture("bbcmicro-search-elite.html")));
            BbcMicroProvider provider = new BbcMicroProvider(transport);

            MediaCatalogueItem[] hits = provider.Search(Root, query, null);
            MediaCatalogueRelease release = provider.ResolveFiles(hits[0]);

            Assert.That(hits.Length, Is.EqualTo(11));
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(1), "the page said there is no page 2");
            Assert.That(release.Files.Length, Is.EqualTo(1));
            Assert.That(release.Files[0].Extension, Is.EqualTo("ssd"));
            Assert.That(release.Pictures.Length, Is.EqualTo(1), "the screenshot from the card");
            Assert.That(transport.FetchedUrls.Count, Is.EqualTo(1), "resolving asked the site nothing");
            Assert.That(provider.UntypedItems(Root).Length, Is.EqualTo(0));
            Assert.That(provider.IndexCheckedAtUtc(Root), Is.Null, "no index, nothing to check");
        }

        [Test]
        public void Search_HonoursTheBound()
        {
            FakeTransport transport = new FakeTransport();
            MediaCatalogueQuery query = new MediaCatalogueQuery("elite", 3);
            transport.OnGet(BbcMicroProvider.BuildSearchUrl(query, 1), Encoding.UTF8.GetBytes(Fixture("bbcmicro-search-elite.html")));

            MediaCatalogueItem[] hits = new BbcMicroProvider(transport).Search(Root, query, null);

            Assert.That(hits.Length, Is.EqualTo(3));
        }

        [Test]
        public void ParseCards_PageWithoutCards_GivesNothing()
        {
            List<MediaCatalogueItem> items = new List<MediaCatalogueItem>();

            BbcMicroProvider.ParseCards(Root, "<html><body>No results</body></html>", items);

            Assert.That(items.Count, Is.EqualTo(0));
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }
    }
}
