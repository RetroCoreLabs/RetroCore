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
    /// The folder-index shape on the six folder pages recorded 2026-10-31 (two Apache servers,
    /// the Color Computer Archive, the Asimov mirror's Bootstrap table, pigwa, VTDA), the two
    /// text indexes, the walk, the search, the on-disk index and the parameters.
    /// </summary>
    [TestFixture]
    public sealed class FolderIndexProviderTests
    {
        private const string Djupdal = "https://www.djupdal.org/tiki/program/disk/";

        private const string Bitsavers = "https://bitsavers.org/bits/Sun/sun2/";

        private const string Cca = "https://colorcomputerarchive.com/repo/Disks/Games/";

        private const string Asimov = "https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/games/strategy/";

        private string _cache = string.Empty;

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _cache = Path.Combine(Path.GetTempPath(), "RetroCoreFolderIndexTests", Guid.NewGuid().ToString("N"));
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

        [Test]
        public void ParseFolderPage_Apache_Djupdal_EveryZipWithItsRoundedSize()
        {
            MediaCatalogueFolder folder = FolderIndexProvider.ParseFolderPage(Djupdal, string.Empty, Fixture("folderindex-djupdal-disk.html"), null);

            Assert.That(folder.Folders.Length, Is.EqualTo(0), "a flat folder of disk zips");
            Assert.That(folder.Files.Length, Is.EqualTo(92), "92 Tiki-100 disk zips on 2026-10-31; the sort links and the parent are not entries");
            Assert.That(folder.Files[0].FileName, Is.EqualTo("assist.zip"));
            Assert.That(folder.Files[0].Path, Is.EqualTo("assist.zip"));
            Assert.That(folder.Files[0].DownloadUrl, Is.EqualTo(Djupdal + "assist.zip"));
            Assert.That(folder.Files[0].SizeBytes, Is.EqualTo(46 * 1024), "Apache rounds to 46K; written down as 46 KiB");
            Assert.That(folder.Files[0].Md5, Is.Null);
        }

        [Test]
        public void ParseFolderPage_Apache_Bitsavers_TapesAndTgz()
        {
            MediaCatalogueFolder folder = FolderIndexProvider.ParseFolderPage(Bitsavers, string.Empty, Fixture("folderindex-bitsavers-sun2.html"), null);

            Assert.That(folder.Files.Length, Is.EqualTo(8), "two tgz and six SunOS 3.5 tapes on 2026-10-31");
            Assert.That(folder.Files[0].FileName, Is.EqualTo("SunOS35-Sun2-local-bin.tgz"));
            Assert.That(folder.Files[1].FileName, Is.EqualTo("SunOS35-Sun2-local-X11-Rel5.tgz"));
            Assert.That(folder.Files[1].SizeBytes, Is.EqualTo(18L * 1024 * 1024));
            Assert.That(folder.Files[2].FileName, Is.EqualTo("SunOS35-Sun2-MC68010-1of5.tap"));
            Assert.That(folder.Files[2].Extension, Is.EqualTo("tap"));
        }

        [Test]
        public void ParseFolderPage_ColorComputerArchive_FoldersThenZips_NamesDecoded()
        {
            MediaCatalogueFolder folder = FolderIndexProvider.ParseFolderPage(Cca, string.Empty, Fixture("folderindex-cca-disks-games.html"), null);

            Assert.That(folder.Folders.Length, Is.EqualTo(3), "the recorded page keeps three of the eight sub-folders");
            Assert.That(folder.Folders[1].Title, Is.EqualTo("Games patched for the Coco 3"), "the link text's %20 is a space");
            Assert.That(folder.Folders[1].Path, Is.EqualTo("Games%20patched%20for%20the%20Coco%203/"), "the path keeps the link's own encoding, so it can be asked for as the page linked it");
            Assert.That(folder.Files.Length, Is.EqualTo(11), "eleven distinct zips on the recorded page; each is linked twice, icon and name");
            Assert.That(folder.Files[0].FileName, Is.EqualTo("3D Brickaway (Avalon Hill).zip"));
            Assert.That(folder.Files[0].DownloadUrl, Is.EqualTo(Cca + "3D%20Brickaway%20(Avalon%20Hill).zip"));
        }

        [Test]
        public void ParseFolderPage_AsimovMirror_ExactBytesFromTheTitle()
        {
            MediaCatalogueFolder folder = FolderIndexProvider.ParseFolderPage(Asimov, string.Empty, Fixture("folderindex-asimov-games-strategy.html"), null);

            Assert.That(folder.Folders.Length, Is.GreaterThan(0));
            Assert.That(folder.Folders[0].Title, Is.EqualTo("ancient_art_of_war"));
            MediaCatalogueFile? moscow = Find(folder.Files, "AtTheGatesOfMoscow-S1.dsk");
            Assert.That(moscow, Is.Not.Null);
            Assert.That(moscow!.SizeBytes, Is.EqualTo(143360), "the row's title says 143360 bytes; the shown 140 KB is rounded");
            Assert.That(moscow!.Extension, Is.EqualTo("dsk"));
        }

        [Test]
        public void ParseFolderPage_PigwaAndVtda_FoldersWithSpaces()
        {
            MediaCatalogueFolder pigwa = FolderIndexProvider.ParseFolderPage("https://ftp.pigwa.net/stuff/collections/AtariSTarchive/", string.Empty, Fixture("folderindex-pigwa-atarist.html"), null);
            Assert.That(pigwa.Folders.Length, Is.GreaterThan(0));
            Assert.That(pigwa.Folders[0].Title, Is.EqualTo("origs"));

            MediaCatalogueFolder vtda = FolderIndexProvider.ParseFolderPage("https://vtda.org/bits/OS/Sun/", string.Empty, Fixture("folderindex-vtda-sun.html"), null);
            Assert.That(vtda.Folders.Length, Is.GreaterThan(1));
            Assert.That(vtda.Folders[0].Title, Is.EqualTo("SunOS 3.5 tapes"));
            Assert.That(vtda.Folders[0].Path, Is.EqualTo("SunOS%203.5%20tapes/"));
        }

        [Test]
        public void ParseFolderPage_Irata_RawPcFloppies_AndTheirFolders()
        {
            // apps.irata.online/IBM_PC/, recorded 2026-11-01: 20 raw .img floppies at the top and
            // 10 folders of more (an OS or a compiler per folder); the site has no robots.txt.
            const string Irata = "https://apps.irata.online/IBM_PC/";
            MediaCatalogueFolder page = FolderIndexProvider.ParseFolderPage(Irata, string.Empty, Fixture("folderindex-irata-ibmpc.html"), new[] { "img", "ima" });

            Assert.That(page.Files.Length, Is.EqualTo(20));
            Assert.That(page.Folders.Length, Is.EqualTo(10));
            Assert.That(page.Files[0].FileName, Is.EqualTo("DisplayWrite 1 (IBM).img"));
            Assert.That(page.Files[0].DownloadUrl, Is.EqualTo(Irata + "DisplayWrite%201%20%28IBM%29.img"));
        }

        [Test]
        public void ParseFolderPage_VtdaPcBootDisks_ImagesOnly_NotTheIsos()
        {
            // vtda.org's DOS and NT boot disks, recorded 2026-11-01: 27 .ima/.img floppies beside
            // .iso CDs, which the PC/AT does not take; robots.txt asks for 60 s between requests.
            const string Vtda = "https://vtda.org/bits/floppy_images/PC/Bootdisks/allbootdisks/";
            MediaCatalogueFolder page = FolderIndexProvider.ParseFolderPage(Vtda, string.Empty, Fixture("folderindex-vtda-pc-bootdisks.html"), new[] { "img", "ima" });

            Assert.That(page.Files.Length, Is.EqualTo(27));
            Assert.That(page.Files[0].FileName, Is.EqualTo("Dos3.3.ima"));
            Assert.That(page.Folders.Length, Is.EqualTo(0), "the parent link and the sort links are not entries");
        }

        [Test]
        public void ParseFolderPage_MirrorServiceSun2Pages_TheTapesAndTheGzippedDisk()
        {
            // The two UK Mirror Service folders shipped for the Sun-2/120, recorded 2026-11-01.
            const string Tapes = "https://www.mirrorservice.org/sites/www.bitsavers.org/bits/Sun/sun2/";
            const string NetBsd = "https://www.mirrorservice.org/pub/NetBSD/arch/sun2/tme/";

            MediaCatalogueFolder tapes = FolderIndexProvider.ParseFolderPage(Tapes, string.Empty, Fixture("folderindex-mirrorservice-bitsavers-sun2.html"), new[] { "tap" });
            MediaCatalogueFolder disk = FolderIndexProvider.ParseFolderPage(NetBsd, string.Empty, Fixture("folderindex-mirrorservice-netbsd-sun2-tme.html"), new[] { "img" });

            Assert.That(tapes.Files.Length, Is.EqualTo(6), "five SunOS 3.5 tapes and the 3.5.2 update; the .tgz files are not tapes");
            Assert.That(tapes.Files[0].FileName, Is.EqualTo("SunOS35-Sun2-MC68010-1of5.tap"));
            Assert.That(disk.Files.Length, Is.EqualTo(1), "the gzipped disk; README, MD5 and SHA512 are not media");
            Assert.That(disk.Files[0].FileName, Is.EqualTo("my-sun2-disk.img.gz"));
            MediaCatalogueItem item = FolderIndexProvider.MakeFileItem(NetBsd, disk.Files[0].Path, disk.Files[0].SizeBytes);
            Assert.That(item.KnownExtensions, Is.EqualTo(new[] { "img" }), "listed as the disk image inside the gzip");
            Assert.That(item.Title, Is.EqualTo("my-sun2-disk"));
        }

        [Test]
        public void ParseFolderPage_OnlyExtensions_KeepsThoseAlone()
        {
            MediaCatalogueFolder folder = FolderIndexProvider.ParseFolderPage(Bitsavers, string.Empty, Fixture("folderindex-bitsavers-sun2.html"), new[] { "tap" });

            Assert.That(folder.Files.Length, Is.EqualTo(6));
            for (int i = 0; i < folder.Files.Length; i++)
            {
                Assert.That(folder.Files[i].Extension, Is.EqualTo("tap"));
            }
        }

        [Test]
        public void ParseTextIndex_AsimovSiteFiles_LinesUnderTheRoot_DownloadUrlsEncoded()
        {
            string indexUrl = "https://mirrors.apple2.org.za/ftp.apple.asimov.net/site_files.txt";
            MediaCatalogueItem[] items = FolderIndexProvider.ParseTextIndex(Asimov, indexUrl, Fixture("folderindex-asimov-site_files.txt"), null);

            Assert.That(items.Length, Is.EqualTo(29), "30 strategy lines in the recorded subset, less the Tetrad .txt note; the documentation and action lines are outside the root");
            for (int i = 0; i < items.Length; i++)
            {
                Assert.That(items[i].IsSingleFile, Is.True);
                Assert.That(items[i].Path, Does.Not.StartWith("./").And.Not.StartWith("images/"));
                Assert.That(items[i].SingleFile!.DownloadUrl, Does.StartWith(Asimov));
                Assert.That(items[i].SingleFile!.DownloadUrl, Does.Not.Contain(" "), "spaces in a name are encoded in the URL");
                Assert.That(items[i].KnownExtensions, Is.Not.Null);
            }
        }

        [Test]
        public void ParseTextIndex_BitsaversIndexByDate_DateAndTimeStripped()
        {
            string indexUrl = "https://bitsavers.org/bits/IndexByDate.txt";
            MediaCatalogueItem[] items = FolderIndexProvider.ParseTextIndex(Bitsavers, indexUrl, Fixture("folderindex-bitsavers-IndexByDate.txt"), null);

            Assert.That(items.Length, Is.GreaterThan(0));
            for (int i = 0; i < items.Length; i++)
            {
                Assert.That(items[i].Path, Does.Not.Contain("Sun/"), "the path is under the root");
                Assert.That(items[i].Path, Does.Not.Match("^\\d{4}-"), "the date and time in front of each line are not part of the path");
                Assert.That(items[i].SingleFile!.DownloadUrl, Does.StartWith(Bitsavers));
            }
        }

        [Test]
        public void ParseTextIndex_GzippedImages_AreTypedAndTitledByTheFileInside()
        {
            // The shape of the zimmers C64 tree and its mirrors: one gzip per disk image.
            const string Root = "https://cbm.example/pub/c64/games/";
            string text = "c64/games/Ghost Town (1984)(Pub).d64.gz\n"
                + "c64/games/Ghost Town.txt.gz\n"
                + "c64/games/Ghost Town.tap.gz\n"
                + "c64/games/readme.gz\n";

            MediaCatalogueItem[] all = FolderIndexProvider.ParseTextIndex(Root, "https://cbm.example/pub/index.txt", text, null);
            MediaCatalogueItem[] d64 = FolderIndexProvider.ParseTextIndex(Root, "https://cbm.example/pub/index.txt", text, new[] { "d64" });

            Assert.That(all.Length, Is.EqualTo(2), "the gzipped text note and the gzip with no inner extension are skipped");
            Assert.That(d64.Length, Is.EqualTo(1), "the extensions setting names the file inside the gzip");
            MediaCatalogueItem item = d64[0];
            Assert.That(item.Title, Is.EqualTo("Ghost Town"));
            Assert.That(item.Year, Is.EqualTo(1984));
            Assert.That(item.KnownExtensions, Is.EqualTo(new[] { "d64" }));
            Assert.That(item.SingleFile!.Extension, Is.EqualTo("gz"), "the download itself is still the gzip");
            Assert.That(item.SingleFile!.DownloadUrl, Is.EqualTo(Root + "Ghost%20Town%20%281984%29%28Pub%29.d64.gz"));
            Assert.That(all[1].KnownExtensions, Is.EqualTo(new[] { "tap" }));
        }

        [Test]
        public void ParseTextIndex_ZimmersTree_FilesUnderTheirFolderLines_NotesAndLinksSkipped()
        {
            // A real excerpt of the mirror's ALLFILES, recorded 2026-11-01: the header, the c64/games
            // folder, the c128 folder with games/40 and games/80, and c128/os/ace with the link line
            // after it. Counts were made by a separate script reading the same lines.
            const string Base = "https://retro-bobbel.de/zimmers/cbm/";
            string text = Fixture("folderindex-zimmers-ALLFILES-excerpt.txt");

            MediaCatalogueItem[] c64 = FolderIndexProvider.ParseTextIndex(Base + "c64/games/", Base + "ALLFILES", text, new[] { "crt", "d64", "d71", "d81", "prg" });
            MediaCatalogueItem[] c128 = FolderIndexProvider.ParseTextIndex(Base + "c128/", Base + "ALLFILES", text, new[] { "d64", "d71", "d81", "prg" });
            MediaCatalogueItem[] everything = FolderIndexProvider.ParseTextIndex(Base + "c128/", Base + "ALLFILES", text, null);

            Assert.That(c64.Length, Is.EqualTo(44), "35 prg and 9 gzipped d64 in c64/games");
            Assert.That(c64[0].SingleFile!.DownloadUrl, Is.EqualTo(Base + "c64/games/10000meters.d64.gz"));
            Assert.That(c64[0].KnownExtensions, Is.EqualTo(new[] { "d64" }));
            Assert.That(c64[c64.Length - 1].Path, Is.EqualTo("star hawx   -tnd.prg"), "spaces inside a name are kept");
            Assert.That(c128.Length, Is.EqualTo(44));
            Assert.That(c128[0].Path, Is.EqualTo("games/40/128Crush.prg"));
            Assert.That(c128[c128.Length - 1].Path, Is.EqualTo("games/80/yahtzee.prg"));
            for (int i = 0; i < everything.Length; i++)
            {
                Assert.That(everything[i].Path, Does.Not.StartWith("-").And.Not.StartWith("*").And.Not.Contain("@ ->"), "descriptions, folder notes and links are not files");
                Assert.That(everything[i].Path, Does.Not.Contain("c64/"), "files of the c64 folder are not under the c128 root");
            }
        }

        [Test]
        public void ParseTextIndex_RootOutsideTheIndexFolder_IsRefused()
        {
            Assert.That(() => FolderIndexProvider.ParseTextIndex("https://other.example/x/", "https://bitsavers.org/bits/IndexByDate.txt", string.Empty, null), Throws.ArgumentException);
        }

        [Test]
        public void BuildIndex_WalksTheFolders_WritesTheCache_AndASecondProviderReadsItOffline()
        {
            _transport.OnGet(Djupdal, FixtureBytes("folderindex-djupdal-disk.html"));
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };
            provider.UseParameters(Djupdal, new Dictionary<string, string>());
            List<int> sizes = new List<int>();

            provider.BuildIndex(Djupdal, null, soFar => sizes.Add(soFar.Length));

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1), "a flat folder: one page");
            Assert.That(sizes, Is.EqualTo(new[] { 92 }));
            MediaCatalogueItem[] hits = provider.Search(Djupdal, new MediaCatalogueQuery("kpm", 0), null);
            Assert.That(hits.Length, Is.GreaterThan(0), "the KP/M system disks");
            Assert.That(provider.IndexCheckedAtUtc(Djupdal), Is.Not.Null);

            FolderIndexProvider again = new FolderIndexProvider(new FakeTransport(), _cache);
            MediaCatalogueItem[] offline = again.Search(Djupdal, new MediaCatalogueQuery(string.Empty, 0), null);
            Assert.That(offline.Length, Is.EqualTo(92), "read from the cache file, no request");
            Assert.That(offline[0].SingleFile!.DownloadUrl, Is.EqualTo(Djupdal + "assist.zip"));
        }

        [Test]
        public void BuildIndex_WithATextIndex_ReadsItOnce_AndDoesNotWalk()
        {
            string indexUrl = "https://mirrors.apple2.org.za/ftp.apple.asimov.net/site_files.txt";
            _transport.OnGet(indexUrl, FixtureBytes("folderindex-asimov-site_files.txt"));
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };
            provider.UseParameters(Asimov, new Dictionary<string, string> { { "index", indexUrl } });

            MediaCatalogueItem[] all = provider.Search(Asimov, new MediaCatalogueQuery(string.Empty, 0), null);

            Assert.That(_transport.FetchedUrls, Is.EqualTo(new[] { indexUrl }), "the index file, never a folder page");
            Assert.That(all.Length, Is.EqualTo(29), "30 strategy lines less the one .txt note");
            MediaCatalogueItem[] two = provider.Search(Asimov, new MediaCatalogueQuery("x", 2), null);
            Assert.That(two.Length, Is.LessThanOrEqualTo(2), "the query's result bound holds");
        }

        [Test]
        public void BuildIndex_TwoRootsNamingOneIndex_ReadTheFileOnce()
        {
            // The Apple II models have one root per Asimov branch, all read from the one 2.5 MB
            // site_files.txt; building them all must not fetch it once per branch.
            string indexUrl = "https://mirrors.apple2.org.za/ftp.apple.asimov.net/site_files.txt";
            string games = "https://mirrors.apple2.org.za/ftp.apple.asimov.net/images/games/";
            _transport.OnGet(indexUrl, FixtureBytes("folderindex-asimov-site_files.txt"));
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };
            provider.UseParameters(Asimov, new Dictionary<string, string> { { "index", indexUrl } });
            provider.UseParameters(games, new Dictionary<string, string> { { "index", indexUrl } });

            provider.BuildIndex(Asimov, null, null);
            provider.BuildIndex(games, null, null);

            Assert.That(_transport.FetchedUrls, Is.EqualTo(new[] { indexUrl }), "one read of the index for both roots");
            Assert.That(provider.Search(games, new MediaCatalogueQuery(string.Empty, 0), null).Length, Is.EqualTo(38), "the second root gets its own lines: 29 strategy and 9 action, the .txt notes left out");
        }

        [Test]
        public void BuildIndex_WalkForbidden_ReadsTheRootOnly()
        {
            string vtda = "https://vtda.org/bits/OS/Sun/";
            _transport.OnGet(vtda, FixtureBytes("folderindex-vtda-sun.html"));
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };
            provider.UseParameters(vtda, new Dictionary<string, string> { { "walk", "no" } });

            provider.BuildIndex(vtda, null, null);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1), "VTDA asks for 60 seconds between requests: no walk, browsing does the rest");
            MediaCatalogueFolder root = provider.Browse(vtda, string.Empty);
            Assert.That(root.Folders.Length, Is.GreaterThan(1));
        }

        [Test]
        public void Browse_ASubFolder_AsksForItAsThePageLinkedIt()
        {
            _transport.OnGet(Cca, FixtureBytes("folderindex-cca-disks-games.html"));
            _transport.OnGet(Cca + "Games%20patched%20for%20the%20Coco%203/", FixtureBytes("folderindex-djupdal-disk.html"));
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };

            MediaCatalogueFolder root = provider.Browse(Cca, string.Empty);
            MediaCatalogueFolder sub = provider.Browse(Cca, root.Folders[1].Path);

            Assert.That(sub.Path, Is.EqualTo("Games%20patched%20for%20the%20Coco%203/"));
            Assert.That(sub.Files[0].Path, Is.EqualTo("Games%20patched%20for%20the%20Coco%203/assist.zip"));
            Assert.That(sub.Files[0].DownloadUrl, Is.EqualTo(Cca + "Games%20patched%20for%20the%20Coco%203/assist.zip"));
        }

        [Test]
        public void MakeFileItem_TitlesFromTheName_TypedByTheExtension()
        {
            MediaCatalogueItem item = FolderIndexProvider.MakeFileItem(Cca, "Sierra Games/Kings Quest (1984)(Sierra).zip", 12345);

            Assert.That(item.Title, Is.EqualTo("Kings Quest"));
            Assert.That(item.Year, Is.EqualTo(1984));
            Assert.That(item.Publisher, Is.EqualTo("Sierra"));
            Assert.That(item.KnownExtensions, Is.EqualTo(new[] { "zip" }));
            Assert.That(item.SingleFile!.SizeBytes, Is.EqualTo(12345));
            Assert.That(item.SingleFile.DownloadUrl, Is.EqualTo(Cca + "Sierra%20Games/Kings%20Quest%20%281984%29%28Sierra%29.zip"));
        }

        [TestCase("41K", 41 * 1024L)]
        [TestCase("12M", 12L * 1024 * 1024)]
        [TestCase("1.5G", 1610612736L)]
        [TestCase("512", 512L)]
        [TestCase("-", -1L)]
        [TestCase("", -1L)]
        public void ParseRoundedSize_ApacheCells(string text, long bytes)
        {
            Assert.That(FolderIndexProvider.ParseRoundedSize(text), Is.EqualTo(bytes));
        }

        [Test]
        public void UseParameters_TakesIndexWalkAndExtensions_RefusesTheRest()
        {
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };

            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "index", "x" }, { "walk", "no" }, { "extensions", "dsk, zip" } }), Throws.Nothing);
            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "prefix", "x" } }), Throws.ArgumentException.With.Message.Contains("prefix"));
        }

        [Test]
        public void UseParameters_Pause_IsSecondsUpToTenMinutes()
        {
            FolderIndexProvider provider = new FolderIndexProvider(_transport, _cache) { WalkPause = TimeSpan.Zero };

            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "pause", "2" } }), Throws.Nothing, "ibiblio's Crawl-delay is 2");
            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "pause", "0.5" } }), Throws.Nothing);
            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "pause", "soon" } }), Throws.ArgumentException.With.Message.Contains("pause"));
            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "pause", "-1" } }), Throws.ArgumentException);
            Assert.That(() => provider.UseParameters(Cca, new Dictionary<string, string> { { "pause", "601" } }), Throws.ArgumentException);
            Assert.That(FolderIndexProvider.DefaultWalkPause, Is.EqualTo(TimeSpan.FromSeconds(1)));
        }

        [Test]
        public void Registry_ShipsTheShape()
        {
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(_transport, _cache);

            Assert.That(registry.Find(FolderIndexProvider.Id), Is.Not.Null);
        }

        private static MediaCatalogueFile? Find(MediaCatalogueFile[] files, string name)
        {
            for (int i = 0; i < files.Length; i++)
            {
                if (files[i].FileName == name)
                {
                    return files[i];
                }
            }
            return null;
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }

        private static byte[] FixtureBytes(string name)
        {
            return Encoding.UTF8.GetBytes(Fixture(name));
        }
    }
}
