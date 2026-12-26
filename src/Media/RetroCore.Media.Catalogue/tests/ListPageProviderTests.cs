//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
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
    /// The list page shape on the real lists it was made for, saved 2026-11-01: Stairway to
    /// Hell's disk list (an excerpt: the page head, 21 rows, the page end) and two files of the
    /// SidecarTridge Atari ST floppy database (whole).
    /// </summary>
    [TestFixture]
    public sealed class ListPageProviderTests
    {
        private const string StairwayList = "https://www.stairwaytohell.com/bbc/archive/diskimages/reclist.php?sort=name&filter=.zip";

        private const string StairwayBase = "https://www.stairwaytohell.com/bbc/archive/diskimages/";

        private const string SidecartA = "https://ataristdb.sidecartridge.com/db/a.csv";

        private const string SidecartBase = "https://ataristdb.sidecartridge.com/";

        private string _cache = string.Empty;

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _cache = Path.Combine(Path.GetTempPath(), "RetroCoreListPageTests", Guid.NewGuid().ToString("N"));
            _transport = new FakeTransport();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_cache))
            {
                Directory.Delete(_cache, recursive: true);
            }
        }

        // ── Finding the layout ──────────────────────────────────────────────

        [Test]
        public void Detect_StairwayToHell_IsAPageOfLinks()
        {
            ListPageSettings found = ListPageProvider.Detect(Fixture("listpage-stairwaytohell-reclist-excerpt.html"), new ListPageSettings());

            Assert.That(found.Layout, Is.EqualTo(ListPageLayout.Links));
        }

        [Test]
        public void Detect_SidecarTridge_IsSemicolonCsv_PathInColumnSix_TitleInColumnOne()
        {
            ListPageSettings found = ListPageProvider.Detect(Fixture("listpage-sidecartridge-a.csv"), new ListPageSettings());

            Assert.That(found.Layout, Is.EqualTo(ListPageLayout.Csv));
            Assert.That(found.Separator, Is.EqualTo(';'));
            Assert.That(found.PathColumn, Is.EqualTo(6));
            Assert.That(found.TitleColumn, Is.EqualTo(1));
            Assert.That(found.GroupColumn, Is.EqualTo(0), "a group is read only when it is given");
        }

        [Test]
        public void Detect_FillsOnlyTheGaps()
        {
            ListPageSettings declared = new ListPageSettings { TitleColumn = 3 };

            ListPageSettings found = ListPageProvider.Detect(Fixture("listpage-sidecartridge-a.csv"), declared);

            Assert.That(found.TitleColumn, Is.EqualTo(3), "a declared column is kept");
            Assert.That(found.PathColumn, Is.EqualTo(6));
            Assert.That(declared.PathColumn, Is.EqualTo(0), "the declared settings are not changed");
            Assert.That(declared.Layout, Is.Null);
        }

        [Test]
        public void Detect_CommaCsvWithAHeaderAndQuotedCommas()
        {
            string text = "Title,Folder,File\n\"Elite, the game\",games,games/elite.ssd\nRepton,games,games/repton.ssd\nChuckie Egg,games,games/chuckie.ssd\n";

            ListPageSettings found = ListPageProvider.Detect(text, new ListPageSettings());
            MediaCatalogueItem[] items = ListPageProvider.Parse("https://x.example/list.csv", "https://x.example/list.csv", text, new ListPageSettings(), out _);

            Assert.That(found.Separator, Is.EqualTo(','));
            Assert.That(found.PathColumn, Is.EqualTo(3));
            Assert.That(found.TitleColumn, Is.EqualTo(1));
            Assert.That(items.Length, Is.EqualTo(3), "the header row is no file");
            Assert.That(items[0].Title, Is.EqualTo("Elite, the game"));
            Assert.That(items[0].SingleFile!.DownloadUrl, Is.EqualTo("https://x.example/games/elite.ssd"));
        }

        // ── Reading the real lists ──────────────────────────────────────────

        [Test]
        public void Parse_StairwayToHell_EveryZipLinkUnderTheList_NoNavigationLinks()
        {
            string html = Fixture("listpage-stairwaytohell-reclist-excerpt.html");

            MediaCatalogueItem[] items = ListPageProvider.Parse(StairwayList, StairwayList, html, new ListPageSettings(), out ListPageSettings used);

            Assert.That(used.Layout, Is.EqualTo(ListPageLayout.Links));
            Assert.That(items.Length, Is.EqualTo(21), "21 rows; the sort links, the parent and the site's pages are left out");
            Assert.That(items[0].Path, Is.EqualTo("Database/10OfTheBestGames.zip"));
            Assert.That(items[0].SingleFile!.DownloadUrl, Is.EqualTo(StairwayBase + "Database/10OfTheBestGames.zip"));
            Assert.That(items[0].KnownExtensions, Is.EqualTo(new[] { "zip" }));
            Assert.That(items[items.Length - 1].Path, Is.EqualTo("Icon/ZorakkTheConqueror.zip"));
            for (int i = 0; i < items.Length; i++)
            {
                Assert.That(items[i].SiteId, Is.EqualTo(ListPageProvider.Id));
                Assert.That(items[i].Root, Is.EqualTo(StairwayList));
            }
        }

        [Test]
        public void Parse_SidecarTridge_TitleFromTheList_PathFromTheSiteRoot_GroupAsPublisher()
        {
            ListPageSettings declared = new ListPageSettings { BaseUrl = SidecartBase, GroupColumn = 5 };

            MediaCatalogueItem[] items = ListPageProvider.Parse(SidecartA, SidecartA, Fixture("listpage-sidecartridge-a.csv"), declared, out _);

            Assert.That(items.Length, Is.EqualTo(158), "every row of a.csv names an .st disk");
            Assert.That(items[0].Title, Is.EqualTo("A 320"));
            Assert.That(items[0].Publisher, Is.EqualTo("AUTOMATION"));
            Assert.That(items[0].Path, Is.EqualTo("AUTOMATION/A_093.ST"));
            Assert.That(items[0].SingleFile!.DownloadUrl, Is.EqualTo("https://ataristdb.sidecartridge.com/AUTOMATION/A_093.ST"));
            Assert.That(items[0].KnownExtensions, Is.EqualTo(new[] { "st" }), "the upper-case extension is read as st");
        }

        [Test]
        public void Parse_WithoutABase_PathsAreRelativeToTheListsFolder()
        {
            MediaCatalogueItem[] items = ListPageProvider.Parse(SidecartA, SidecartA, Fixture("listpage-sidecartridge-a.csv"), new ListPageSettings(), out _);

            Assert.That(items[0].SingleFile!.DownloadUrl, Is.EqualTo("https://ataristdb.sidecartridge.com/db/AUTOMATION/A_093.ST"));
        }

        [Test]
        public void Parse_Extensions_KeepOnlyThose()
        {
            ListPageSettings declared = new ListPageSettings { OnlyExtensions = new[] { "ssd" } };

            MediaCatalogueItem[] items = ListPageProvider.Parse(StairwayList, StairwayList, Fixture("listpage-stairwaytohell-reclist-excerpt.html"), declared, out _);

            Assert.That(items.Length, Is.EqualTo(0), "the page links zips only");
        }

        // ── The provider: all lists, kept, browsed ──────────────────────────

        [Test]
        public void Index_ReadsTheRootAndEveryMorePage_SamePathOnce_AndKeepsItOnDisk()
        {
            _transport.OnGet(SidecartA, Encoding.UTF8.GetBytes(Fixture("listpage-sidecartridge-a.csv")));
            _transport.OnGet("https://ataristdb.sidecartridge.com/db/_.csv", Encoding.UTF8.GetBytes(Fixture("listpage-sidecartridge-_.csv")));
            _transport.OnGet("https://ataristdb.sidecartridge.com/db/b.csv", Encoding.UTF8.GetBytes(Fixture("listpage-sidecartridge-a.csv")));
            ListPageProvider provider = new ListPageProvider(_transport, _cache) { PagePause = TimeSpan.Zero };
            provider.UseParameters(SidecartA, new Dictionary<string, string> { { "base", SidecartBase }, { "pages", "_.csv, b.csv" }, { "group", "5" } });

            MediaCatalogueItem[] all = provider.Search(SidecartA, new MediaCatalogueQuery(string.Empty, 0), null);
            int newest = CountLines(Fixture("listpage-sidecartridge-_.csv"));

            // _.csv holds 82 rows; one of them is a.csv's Silly Venture disk, which a.csv writes as
            // a full http address and _.csv as a path: the same release, kept once.
            Assert.That(newest, Is.EqualTo(82));
            Assert.That(all.Length, Is.EqualTo(158 + newest - 1), "b.csv repeats a.csv here, and is kept once");
            Assert.That(_transport.FetchedUrls, Is.EqualTo(new[] { SidecartA, "https://ataristdb.sidecartridge.com/db/_.csv", "https://ataristdb.sidecartridge.com/db/b.csv" }));

            ListPageProvider again = new ListPageProvider(_transport, _cache);
            again.UseParameters(SidecartA, new Dictionary<string, string> { { "base", SidecartBase }, { "pages", "_.csv, b.csv" }, { "group", "5" } });
            MediaCatalogueItem[] kept = again.Search(SidecartA, new MediaCatalogueQuery("A_093", 0), null);
            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(3), "the second provider read the index from disk");
            Assert.That(kept.Length, Is.EqualTo(1));
            Assert.That(kept[0].SingleFile!.DownloadUrl, Is.EqualTo("https://ataristdb.sidecartridge.com/AUTOMATION/A_093.ST"));
            Assert.That(again.IndexCheckedAtUtc(SidecartA), Is.Not.Null);
        }

        [Test]
        public void Browse_ShowsTheFirstFolders_ThenTheirFiles()
        {
            _transport.OnGet(StairwayList, Encoding.UTF8.GetBytes(Fixture("listpage-stairwaytohell-reclist-excerpt.html")));
            ListPageProvider provider = new ListPageProvider(_transport, _cache);

            MediaCatalogueFolder top = provider.Browse(StairwayList, string.Empty);
            MediaCatalogueFolder database = provider.Browse(StairwayList, "Database/");

            Assert.That(top.Files.Length, Is.EqualTo(0));
            Assert.That(top.Folders.Length, Is.GreaterThan(1));
            Assert.That(top.Folders[0].Title, Is.EqualTo("Database"));
            Assert.That(database.Files.Length, Is.GreaterThanOrEqualTo(1));
            Assert.That(database.Files[0].Path, Is.EqualTo("Database/10OfTheBestGames.zip"));
        }

        [Test]
        public void CheckForUpdates_CountsAddedAndGone()
        {
            string csv = "\"One\";\"x/one.st\"\n\"Two\";\"x/two.st\"\n";
            _transport.OnGet("https://y.example/db/a.csv", Encoding.UTF8.GetBytes(csv));
            ListPageProvider provider = new ListPageProvider(_transport, _cache);
            provider.BuildIndex("https://y.example/db/a.csv", null, null);

            _transport.OnGet("https://y.example/db/a.csv", Encoding.UTF8.GetBytes("\"Two\";\"x/two.st\"\n\"Three\";\"x/three.st\"\n"));
            int changes = provider.CheckForUpdates("https://y.example/db/a.csv", false, null);

            Assert.That(changes, Is.EqualTo(2), "one gone, one added");
            Assert.That(provider.Search("https://y.example/db/a.csv", new MediaCatalogueQuery("three", 0), null).Length, Is.EqualTo(1));
        }

        // ── The settings ────────────────────────────────────────────────────

        [Test]
        public void Settings_RoundTripThroughParameters_AndRefuseWhatTheyDoNotTake()
        {
            Dictionary<string, string> given = new Dictionary<string, string>
            {
                { "layout", "csv" }, { "base", "https://s.example/files" }, { "pages", "b.csv,c.csv" }, { "separator", "tab" },
                { "path", "6" }, { "title", "1" }, { "group", "5" }, { "extensions", ".ST, msa" }, { "pause", "2" },
            };

            ListPageSettings s = ListPageSettings.FromParameters("r", given);
            Dictionary<string, string> back = s.ToParameters();

            Assert.That(s.BaseUrl, Is.EqualTo("https://s.example/files/"));
            Assert.That(s.Separator, Is.EqualTo('\t'));
            Assert.That(s.OnlyExtensions, Is.EqualTo(new[] { "st", "msa" }));
            Assert.That(back["layout"], Is.EqualTo("csv"));
            Assert.That(back["separator"], Is.EqualTo("tab"));
            Assert.That(back["pages"], Is.EqualTo("b.csv,c.csv"));
            Assert.That(back["extensions"], Is.EqualTo("st,msa"));
            Assert.That(back["pause"], Is.EqualTo("2"));
            Assert.That(ListPageSettings.FromParameters("r", back).ToParameters(), Is.EqualTo(back));
            Assert.That(new ListPageSettings().ToParameters(), Is.Empty, "nothing declared, nothing written");
            Assert.Throws<ArgumentException>(() => ListPageSettings.FromParameters("r", new Dictionary<string, string> { { "index", "x" } }));
            Assert.Throws<ArgumentException>(() => ListPageSettings.FromParameters("r", new Dictionary<string, string> { { "layout", "json" } }));
            Assert.Throws<ArgumentException>(() => ListPageSettings.FromParameters("r", new Dictionary<string, string> { { "path", "first" } }));
        }

        [Test]
        public void Registry_HasTheShape()
        {
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, _cache);

            Assert.That(registry.Find(ListPageProvider.Id), Is.InstanceOf<ListPageProvider>());
        }

        private static int CountLines(string text)
        {
            int n = 0;
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length > 0)
                {
                    n++;
                }
            }
            return n;
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }
    }
}
