//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The World of Dragon provider against replies recorded from the site on 2026-10-31 (trimmed
    /// to a few entries). Nothing here touches the network; the fake transport also counts
    /// requests so the two-level walk and the index cache are proved, not assumed.
    /// </summary>
    [TestFixture]
    public sealed class WorldOfDragonProviderTests
    {
        private const string DragonRoot = "downloads/Software/Dragon";

        private const string CocoRoot = "downloads/Software/CoCo";

        private const string EmptyListing = "{\"files\":{}}";

        private string _cacheDir = string.Empty;

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _cacheDir = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCatalogueTests", Guid.NewGuid().ToString("N"));
            _transport = new FakeTransport();

            _transport.OnListing(DragonRoot, Fixture("wod-dragon-root.json"));
            _transport.OnListing(DragonRoot + "/Dragon Data Ltd", Fixture("wod-dragon-dragon-data-ltd.json"));
            _transport.OnListing(DragonRoot + "/Dragon Data Ltd/Monsters & Magic", Fixture("wod-dragon-monsters-and-magic.json"));
            _transport.OnListing(DragonRoot + "/Abacus", EmptyListing);
            _transport.OnListing(DragonRoot + "/Abrasco", EmptyListing);
            _transport.OnListing(DragonRoot + "/Accord Data", EmptyListing);

            _transport.OnListing(CocoRoot, Fixture("wod-coco-root.json"));
            _transport.OnListing(CocoRoot + "/CoCo_Disk_Applications", Fixture("wod-coco-disk-applications.json"));
            _transport.OnListing(CocoRoot + "/CoCo_Disk_Demos", EmptyListing);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_cacheDir))
            {
                Directory.Delete(_cacheDir, recursive: true);
            }
        }

        [Test]
        public void ListingForm_IsPostedAsActionFilesAndDir()
        {
            Assert.That(WorldOfDragonProvider.BuildListingForm("downloads/Software/Dragon/Dragon Data Ltd"),
                Is.EqualTo("action=files&dir=downloads%2FSoftware%2FDragon%2FDragon%20Data%20Ltd"));
        }

        [Test]
        public void DownloadUrl_EncodesEachSegmentAndKeepsSlashes()
        {
            string url = WorldOfDragonProvider.BuildDownloadUrl("downloads/Software/Dragon/Dragon Data Ltd/Monsters & Magic/Monsters & Magic (1983)(Dragon Data Ltd)[!].cas");

            Assert.That(url, Is.EqualTo("https://archive.worldofdragon.org/browse/downloads/Software/Dragon/Dragon%20Data%20Ltd/Monsters%20%26%20Magic/Monsters%20%26%20Magic%20%281983%29%28Dragon%20Data%20Ltd%29%5B%21%5D.cas"));
        }

        [Test]
        public void Browse_Root_ListsPublisherFoldersAndLooseFile()
        {
            WorldOfDragonProvider provider = NewProvider();

            MediaCatalogueFolder folder = provider.Browse(DragonRoot, string.Empty);

            Assert.That(folder.Path, Is.EqualTo(DragonRoot));
            Assert.That(folder.Folders.Length, Is.EqualTo(4));
            Assert.That(folder.Files.Length, Is.EqualTo(1));
            Assert.That(folder.Folders[0].Title, Is.EqualTo("Abacus"));
            Assert.That(folder.Folders[0].Publisher, Is.EqualTo(string.Empty), "a root-level folder has no publisher above it");
            Assert.That(folder.Folders[0].Path, Is.EqualTo(DragonRoot + "/Abacus"));
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(1));
        }

        [Test]
        public void Browse_PublisherFolder_TitleFoldersCarryThePublisher()
        {
            WorldOfDragonProvider provider = NewProvider();

            MediaCatalogueFolder folder = provider.Browse(DragonRoot, DragonRoot + "/Dragon Data Ltd");

            Assert.That(folder.Folders.Length, Is.EqualTo(4));
            Assert.That(folder.Files.Length, Is.EqualTo(2));
            MediaCatalogueItem monsters = Find(folder.Folders, "Monsters & Magic");
            Assert.That(monsters.Publisher, Is.EqualTo("Dragon Data Ltd"));
            Assert.That(monsters.IsSingleFile, Is.False);
        }

        [Test]
        public void Search_Dragon_WalksRootPlusEachPublisherOnce_ThenAnswersFromTheIndexFile()
        {
            WorldOfDragonProvider provider = NewProvider();

            MediaCatalogueItem[] hits = provider.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null);

            // 1 (root) + 4 (each root folder) requests; the title folders themselves are not opened.
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(5));
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].Title, Is.EqualTo("Monsters & Magic"));
            Assert.That(hits[0].Publisher, Is.EqualTo("Dragon Data Ltd"));
            Assert.That(hits[0].Path, Is.EqualTo(DragonRoot + "/Dragon Data Ltd/Monsters & Magic"));

            // A second search, even on a new provider instance, reads the index from disk.
            WorldOfDragonProvider again = NewProvider();
            MediaCatalogueItem[] hits2 = again.Search(DragonRoot, new MediaCatalogueQuery("magic", 0), null);
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(5), "no new request after the index is on disk");
            Assert.That(hits2.Length, Is.EqualTo(1));
            Assert.That(hits2[0].Path, Is.EqualTo(hits[0].Path));
        }

        [Test]
        public void Search_Dragon_SkipsPicturesDocumentsAndPartialFiles()
        {
            WorldOfDragonProvider provider = NewProvider();

            MediaCatalogueItem[] everything = provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);

            // 4 title folders under Dragon Data Ltd. The root's .filepart and the publisher's .jpg and .pdf are not releases.
            Assert.That(everything.Length, Is.EqualTo(4));
            for (int i = 0; i < everything.Length; i++)
            {
                Assert.That(everything[i].IsSingleFile, Is.False, everything[i].Title);
            }
        }

        [Test]
        public void Search_MatchesEveryWord_AgainstTitleAndPublisher()
        {
            WorldOfDragonProvider provider = NewProvider();

            Assert.That(provider.Search(DragonRoot, new MediaCatalogueQuery("dragon data", 0), null).Length, Is.EqualTo(4), "publisher words match");
            Assert.That(provider.Search(DragonRoot, new MediaCatalogueQuery("magic astroblast", 0), null).Length, Is.EqualTo(0), "all words must match one release");
            Assert.That(provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 2), null).Length, Is.EqualTo(2), "the bound is honoured");
        }

        [Test]
        public void Search_Coco_LooseZipsAtRootAndInCategoryFolders_AreSingleFileReleases()
        {
            WorldOfDragonProvider provider = NewProvider();

            MediaCatalogueItem[] everything = provider.Search(CocoRoot, new MediaCatalogueQuery(string.Empty, 0), null);

            Assert.That(_transport.PostedForms.Count, Is.EqualTo(3), "root + 2 category folders");
            Assert.That(everything.Length, Is.EqualTo(6), "3 zips in the root + 3 zips in CoCo_Disk_Applications");

            MediaCatalogueItem mortar = Find(everything, "A Mazing World of Malcom Mortar");
            Assert.That(mortar.IsSingleFile, Is.True);
            Assert.That(mortar.Year, Is.EqualTo(1987));
            Assert.That(mortar.Publisher, Is.EqualTo("ZCT Systems"));
            Assert.That(mortar.SingleFile!.SizeBytes, Is.EqualTo(10424));
            Assert.That(mortar.SingleFile.Extension, Is.EqualTo("zip"));

            // Corrected 2026-10-31: CoCo_Disk_Applications is one of the seven category folders the
            // CoCo root holds (measured on the live site), not a publisher. The file inside it gets
            // the category, and no publisher, since its name names none.
            MediaCatalogueItem bbs = Find(everything, "BBS-Board Bulletin System");
            Assert.That(bbs.Category, Is.EqualTo("Disk Applications"), "a file in a category folder gets that category");
            Assert.That(bbs.Publisher, Is.EqualTo(string.Empty), "a category folder is not a publisher");
            Assert.That(mortar.Category, Is.EqualTo(string.Empty), "a zip at the root is in no category folder");
        }

        [TestCase("downloads/Software/CoCo", "downloads/Software/CoCo/CoCo_Disk_Demos/Some Demo.zip", "Disk Demos", "CoCo_Disk_Demos")]
        [TestCase("downloads/Software/CoCo", "downloads/Software/CoCo/CoCo_Disk_Operating_Systems/OS9.zip", "Disk Operating Systems", "CoCo_Disk_Operating_Systems")]
        [TestCase("downloads/Software/CoCo", "downloads/Software/CoCo/Microdeal/Game", "", "")]
        [TestCase("downloads/Software/CoCo", "downloads/Software/CoCo/CoCo_Disk_Demos", "", "")]
        [TestCase("downloads/Software/Dragon", "downloads/Software/Dragon/Dragon Data Ltd/Berserk", "", "")]
        [TestCase("downloads/Software/CoCo", "elsewhere/CoCo_Disk_Demos/x.zip", "", "")]
        public void CategoryFolderOf_ReadsOnlyFoldersNamedAfterTheRoot(string root, string path, string category, string folder)
        {
            // The real CoCo root folder names, measured 2026-10-31; the Dragon root is publishers only.
            Assert.That(WorldOfDragonProvider.CategoryFolderOf(root, path, out string folderName), Is.EqualTo(category));
            Assert.That(folderName, Is.EqualTo(folder));
        }

        [Test]
        public void Index_TitleFoldersStartUntyped_LooseFilesAreTypedByTheirOwnExtension()
        {
            WorldOfDragonProvider provider = NewProvider();
            MediaCatalogueItem[] everything = provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);

            MediaCatalogueItem[] untyped = provider.UntypedItems(DragonRoot);

            Assert.That(everything.Length, Is.EqualTo(4), "the four title folders of Dragon Data Ltd");
            Assert.That(untyped.Length, Is.EqualTo(4), "a title folder's files are not known until it is listed");
            Assert.That(provider.IndexCheckedAtUtc(DragonRoot), Is.Not.Null);
            Assert.That((DateTime.UtcNow - provider.IndexCheckedAtUtc(DragonRoot)!.Value).TotalMinutes, Is.LessThan(5));

            MediaCatalogueItem[] coco = provider.Search(CocoRoot, new MediaCatalogueQuery(string.Empty, 0), null);
            Assert.That(coco.Length, Is.EqualTo(6));
            for (int i = 0; i < coco.Length; i++)
            {
                Assert.That(coco[i].KnownExtensions, Is.EqualTo(new[] { "zip" }), coco[i].Title + " is one zip, so its type is zip until unpacked");
            }
            Assert.That(provider.UntypedItems(CocoRoot).Length, Is.EqualTo(0));
        }

        [Test]
        public void RecordExtensions_WritesTheTypeIntoTheIndexFile_SoANewProviderSeesIt()
        {
            WorldOfDragonProvider provider = NewProvider();
            MediaCatalogueItem monsters = Find(provider.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null), "Monsters & Magic");
            Assert.That(monsters.HasKnownExtensions, Is.False);

            provider.RecordExtensions(monsters, new[] { "cas", "wav" });

            MediaCatalogueItem again = Find(provider.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null), "Monsters & Magic");
            Assert.That(again.KnownExtensions, Is.EqualTo(new[] { "cas", "wav" }));
            Assert.That(provider.UntypedItems(DragonRoot).Length, Is.EqualTo(3), "one of four is typed now");

            // A second provider over the same cache folder reads the type from disk without asking the site.
            int requests = _transport.PostedForms.Count;
            WorldOfDragonProvider fresh = NewProvider();
            MediaCatalogueItem fromDisk = Find(fresh.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null), "Monsters & Magic");
            Assert.That(fromDisk.KnownExtensions, Is.EqualTo(new[] { "cas", "wav" }));
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(requests));
        }

        [Test]
        public void CheckForUpdates_Shallow_ListsTheRoot_AndOnlyThePublisherWhoseTimeChanged()
        {
            WorldOfDragonProvider provider = NewProvider();
            provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);
            MediaCatalogueItem monsters = Find(provider.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null), "Monsters & Magic");
            provider.RecordExtensions(monsters, new[] { "cas", "wav" });
            int before = _transport.PostedForms.Count;

            // Nothing changed on the site: the root is listed, nothing else, and nothing is lost.
            Assert.That(provider.CheckForUpdates(DragonRoot, deep: false, null), Is.EqualTo(0));
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(before + 1), "one request: the root");

            // Dragon Data Ltd gets a new title folder: its mtime moves in the root listing, and the
            // folder listing shows the new folder. Recorded on 2026-10-31 as 1743495101 and 1571657070.
            string root = Fixture("wod-dragon-root.json").Replace("\"mtime\": 1743495101", "\"mtime\": 1743495999");
            string ddl = Fixture("wod-dragon-dragon-data-ltd.json").Replace(
                "\"Monsters & Magic\": {",
                "\"Zaxxon\": {\"basename\": \"Zaxxon\", \"filetype\": \"dir\", \"is_dir\": true, \"mtime\": 1700000000, \"url_path\": \"downloads/Software/Dragon/Dragon Data Ltd/Zaxxon\"}, \"Monsters & Magic\": {");
            _transport.OnListing(DragonRoot, root);
            _transport.OnListing(DragonRoot + "/Dragon Data Ltd", ddl);
            before = _transport.PostedForms.Count;

            int changes = provider.CheckForUpdates(DragonRoot, deep: false, null);

            Assert.That(changes, Is.EqualTo(1), "one title folder added");
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(before + 2), "the root and the one changed publisher; Abacus, Abrasco and Accord Data are not listed again");
            MediaCatalogueItem[] all = provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);
            Assert.That(all.Length, Is.EqualTo(5));
            Find(all, "Zaxxon");
            Assert.That(Find(all, "Monsters & Magic").KnownExtensions, Is.EqualTo(new[] { "cas", "wav" }), "an unchanged title folder keeps its recorded type");
        }

        [Test]
        public void CheckForUpdates_ATitleFolderWhoseTimeChanged_LosesItsRecordedType()
        {
            WorldOfDragonProvider provider = NewProvider();
            MediaCatalogueItem monsters = Find(provider.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null), "Monsters & Magic");
            provider.RecordExtensions(monsters, new[] { "cas", "wav" });

            // The publisher folder and the title folder both carry a new mtime: a file inside was replaced.
            string root = Fixture("wod-dragon-root.json").Replace("\"mtime\": 1743495101", "\"mtime\": 1743495999");
            string ddl = Fixture("wod-dragon-dragon-data-ltd.json").Replace("\"mtime\": 1571657070", "\"mtime\": 1571657999");
            _transport.OnListing(DragonRoot, root);
            _transport.OnListing(DragonRoot + "/Dragon Data Ltd", ddl);

            int changes = provider.CheckForUpdates(DragonRoot, deep: false, null);

            Assert.That(changes, Is.EqualTo(1));
            MediaCatalogueItem again = Find(provider.Search(DragonRoot, new MediaCatalogueQuery("monsters", 0), null), "Monsters & Magic");
            Assert.That(again.HasKnownExtensions, Is.False, "the background typer looks at it again");
            Assert.That(Find(provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null), "Astroblast").HasKnownExtensions, Is.False);
        }

        [Test]
        public void CheckForUpdates_Deep_ListsEveryPublisher_AndAVanishedPublisherTakesItsTitlesAlong()
        {
            WorldOfDragonProvider provider = NewProvider();
            provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);
            int before = _transport.PostedForms.Count;

            Assert.That(provider.CheckForUpdates(DragonRoot, deep: true, null), Is.EqualTo(0));
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(before + 5), "the root and all four publishers, like the first build");

            // Dragon Data Ltd disappears from the root.
            System.Text.Json.Nodes.JsonNode root = System.Text.Json.Nodes.JsonNode.Parse(Fixture("wod-dragon-root.json"))!;
            root["files"]!.AsObject().Remove("Dragon Data Ltd");
            _transport.OnListing(DragonRoot, root.ToJsonString());

            int changes = provider.CheckForUpdates(DragonRoot, deep: false, null);

            Assert.That(changes, Is.EqualTo(4), "its four title folders are gone");
            Assert.That(provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null).Length, Is.EqualTo(0));
        }

        [Test]
        public void BuildIndex_HandsOverTheReleasesAfterEveryListing_AndAllOfThemFromACachedIndex()
        {
            WorldOfDragonProvider provider = NewProvider();
            List<int> sizes = new List<int>();

            provider.BuildIndex(DragonRoot, null, soFar => sizes.Add(soFar.Length));

            // The root listing (no loose releases), then each of the four publishers in the order
            // the site lists them; only Dragon Data Ltd, the last, has title folders.
            Assert.That(sizes, Is.EqualTo(new[] { 0, 0, 0, 0, 4 }));
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(5));

            sizes.Clear();
            new WorldOfDragonProvider(_transport, _cacheDir).BuildIndex(DragonRoot, null, soFar => sizes.Add(soFar.Length));
            Assert.That(sizes, Is.EqualTo(new[] { 4 }), "an index on disk is handed over whole, at once");
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(5), "and asks the site nothing");
        }

        [Test]
        public void ResolveFiles_TitleFolder_SplitsMediaFromPictures()
        {
            WorldOfDragonProvider provider = NewProvider();
            MediaCatalogueItem monsters = Find(provider.Browse(DragonRoot, DragonRoot + "/Dragon Data Ltd").Folders, "Monsters & Magic");

            MediaCatalogueRelease release = provider.ResolveFiles(monsters);

            Assert.That(release.Files.Length, Is.EqualTo(2), ".cas and .wav");
            Assert.That(release.Pictures.Length, Is.EqualTo(6), "folder, inlay, tape and three screenshots");
            MediaCatalogueFile cas = FindFile(release.Files, "cas");
            Assert.That(cas.FileName, Is.EqualTo("Monsters & Magic (1983)(Dragon Data Ltd)[!].cas"));
            Assert.That(cas.SizeBytes, Is.EqualTo(17970));
            Assert.That(cas.DownloadUrl, Does.StartWith("https://archive.worldofdragon.org/browse/downloads/Software/Dragon/Dragon%20Data%20Ltd/"));
        }

        [Test]
        public void ResolveFiles_CartridgeGame_OffersTheRomForTheCartridgePort()
        {
            // Recorded from the live site 2026-10-31: Berserk is a cartridge game, and the site keeps
            // the cartridge image as a loose .rom beside the tape versions, the manual and pictures.
            _transport.OnListing(DragonRoot + "/Dragon Data Ltd/Berserk", Fixture("wod-dragon-berserk.json"));
            WorldOfDragonProvider provider = NewProvider();
            MediaCatalogueItem berserk = new MediaCatalogueItem(WorldOfDragonProvider.Id, DragonRoot, DragonRoot + "/Dragon Data Ltd/Berserk", "Berserk", "Dragon Data Ltd", 0, string.Empty, null);

            MediaCatalogueRelease release = provider.ResolveFiles(berserk);

            Assert.That(release.Files.Length, Is.EqualTo(5), ".rom, .cas, .wav and the two manual PDFs; the pictures are kept apart");
            Assert.That(release.Pictures.Length, Is.EqualTo(6), "Cart, PCB, folder and three screenshots");
            MediaCatalogueFile rom = FindFile(release.Files, "rom");
            Assert.That(rom.FileName, Is.EqualTo("Berserk (1982)(Dragon Data Ltd)[!].rom"));
            Assert.That(rom.IsZip, Is.False);

            // The Dragon's cartridge port takes .rom, .ccc and .cco, so the picker's Online tab offers this file for it.
            MediaPickRequest cartridge = new MediaPickRequest(RetroCore.Abstractions.Machines.MachineMediaType.Cartridges, new[] { ".rom", ".ccc", ".cco" }, "cartridge");
            Assert.That(cartridge.AcceptsFile(rom.FileName), Is.True);
            Assert.That(cartridge.AcceptsFile(FindFile(release.Files, "cas").FileName), Is.False, "a tape is not offered for the cartridge port");
            Assert.That(cartridge.AcceptsFile(FindFile(release.Files, "pdf").FileName), Is.False, "a manual is not offered either");
        }

        [Test]
        public void ResolveFiles_SingleFileRelease_NeedsNoRequest()
        {
            WorldOfDragonProvider provider = NewProvider();
            MediaCatalogueItem mortar = Find(provider.Search(CocoRoot, new MediaCatalogueQuery("mortar", 0), null), "A Mazing World of Malcom Mortar");
            int requestsBefore = _transport.PostedForms.Count;

            MediaCatalogueRelease release = provider.ResolveFiles(mortar);

            Assert.That(_transport.PostedForms.Count, Is.EqualTo(requestsBefore));
            Assert.That(release.Files.Length, Is.EqualTo(1));
            Assert.That(release.Pictures.Length, Is.EqualTo(0));
        }

        [Test]
        public void Download_WritesThroughAPartFile_AndLeavesOnlyTheFinalFile()
        {
            WorldOfDragonProvider provider = NewProvider();
            byte[] body = { 0x55, 0x3C, 0x00, 0x01 };
            MediaCatalogueFile file = new MediaCatalogueFile(WorldOfDragonProvider.Id, "x/y.cas", "y.cas", body.Length, null, "https://example.invalid/y.cas");
            _transport.OnGet(file.DownloadUrl, body);
            string destination = Path.Combine(_cacheDir, "dl", "y.cas");

            provider.Download(file, destination, null);

            Assert.That(File.ReadAllBytes(destination), Is.EqualTo(body));
            Assert.That(File.Exists(destination + ".part"), Is.False);
        }

        [Test]
        public void InvalidateIndex_MakesTheNextSearchWalkTheSiteAgain()
        {
            WorldOfDragonProvider provider = NewProvider();
            provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(5));

            provider.InvalidateIndex(DragonRoot);
            provider.Search(DragonRoot, new MediaCatalogueQuery(string.Empty, 0), null);

            Assert.That(_transport.PostedForms.Count, Is.EqualTo(10));
        }

        private WorldOfDragonProvider NewProvider()
        {
            return new WorldOfDragonProvider(_transport, _cacheDir);
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }

        private static MediaCatalogueItem Find(MediaCatalogueItem[] items, string title)
        {
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Title == title)
                {
                    return items[i];
                }
            }
            Assert.Fail("No release titled '" + title + "'.");
            throw new InvalidOperationException();
        }

        private static MediaCatalogueFile FindFile(MediaCatalogueFile[] files, string extension)
        {
            for (int i = 0; i < files.Length; i++)
            {
                if (files[i].Extension == extension)
                {
                    return files[i];
                }
            }
            Assert.Fail("No file with extension '" + extension + "'.");
            throw new InvalidOperationException();
        }
    }
}
