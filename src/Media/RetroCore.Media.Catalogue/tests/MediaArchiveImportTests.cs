//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// A whole-site zip the user downloaded by hand, imported once and then listed with no
    /// network: unpacked, its table read, the releases written beside the files and read back.
    /// </summary>
    /// <remarks>
    /// The table is a 15-row excerpt of the real <c>index.html</c> inside bbcmicro.co.uk's
    /// <c>BBCMicroDiscs.zip</c> (downloaded 2026-11-01, built by the site 28 June 2026), with
    /// its four kinds of row: a plain game, a title with its article in its own column ("The"
    /// "Mine"), a disk holding two games (<c>Disc999-ForestOfDoom.ssd</c>), a game with no file
    /// (Polecat), and a file name the real zip does not hold (<c>Disc106-ReptonTheLostRealmsD.ssd</c>,
    /// the only one of 4 145 named). The test zip is built around it with the folder layout the
    /// real zip uses (<c>001/Disc001-BananaMan.ssd</c>); the disks are a few bytes each.
    /// </remarks>
    [TestFixture]
    public sealed class MediaArchiveImportTests
    {
        private const string ZipName = "BBCMicroDiscs.zip";

        // The members the excerpt names, as the real zip lays them out.
        private static readonly string[] s_disks =
        {
            "001/Disc001-BananaMan.ssd", "001/Disc001-BugBlaster.ssd", "001/Disc001-CylonAttackAFSTD.ssd",
            "001/Disc001-DemonDecorator.ssd", "001/Disc001-FelixInTheFactory.ssd", "001/Disc001-Hunchback.ssd",
            "001/Disc001-KillerGorilla.ssd", "001/Disc001-Meteors.ssd", "001/Disc001-MissileControl.ssd",
            "001/Disc001-Monsters.ssd", "004/Disc004-Mine.ssd", "999/Disc999-ForestOfDoom.ssd",
        };

        private string _temp = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "RetroCoreArchiveImport-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_temp);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_temp))
            {
                Directory.Delete(_temp, recursive: true);
            }
        }

        [Test]
        public void Import_TheBbcArchive_ReadsItsTableOfGames()
        {
            string zip = BuildBbcZip(extraDisk: "extra/Disc999-Bonus Game (1984)(Acornsoft).ssd");

            MediaArchiveImportResult result = MediaArchiveImport.Import(zip, Archives(), null);

            Assert.That(result.Root, Is.EqualTo("BBCMicroDiscs"));
            Assert.That(result.TableMember, Is.EqualTo("index.html"));
            Assert.That(result.FilesUnpacked, Is.EqualTo(s_disks.Length + 3), "12 disks, the extra disk, index.html and readme.html");
            Assert.That(result.RowsWithoutFile, Is.EqualTo(1), "Polecat names no file");
            Assert.That(result.MissingFiles, Is.EqualTo(new[] { "Disc106-ReptonTheLostRealmsD.ssd" }));
            Assert.That(result.ExtraFiles, Is.EqualTo(1));
            Assert.That(result.Items.Length, Is.EqualTo(13 + 1), "13 table rows with a disk (Forest Of Doom twice) and the extra disk");

            MediaCatalogueItem banana = result.Items[0];
            Assert.That(banana.Title, Is.EqualTo("Banana Man"));
            Assert.That(banana.Publisher, Is.EqualTo("MRM Software"));
            Assert.That(banana.Year, Is.EqualTo(1983));
            Assert.That(banana.Category, Is.EqualTo("Maze"), "the genre is the category the filter bar offers");
            Assert.That(banana.SingleFile!.Path, Is.EqualTo("001/Disc001-BananaMan.ssd"));
            Assert.That(banana.KnownExtensions, Is.EqualTo(new[] { "ssd" }));
            Assert.That(Find(result.Items, "004/Disc004-Mine.ssd")[0].Title, Is.EqualTo("The Mine"), "the article column goes in front");
            Assert.That(Find(result.Items, "001/Disc001-CylonAttackAFSTD.ssd")[0].Publisher, Is.EqualTo("A&F Software"), "entities are decoded");

            List<MediaCatalogueItem> forest = Find(result.Items, "999/Disc999-ForestOfDoom.ssd");
            Assert.That(forest.Count, Is.EqualTo(2), "one disk, two games, two releases");
            Assert.That(forest[1].Title, Is.EqualTo("The Forest Of Doom (AKA The Forest Of Evil)"));
            Assert.That(forest[1].Year, Is.EqualTo(2020));

            MediaCatalogueItem extra = result.Items[result.Items.Length - 1];
            Assert.That(extra.Title, Is.EqualTo("Disc999-Bonus Game"), "a disk no row names is listed by its file name");
            Assert.That(extra.Year, Is.EqualTo(1984));

            Assert.That(File.ReadAllBytes(Path.Combine(result.Folder, "001", "Disc001-BananaMan.ssd")), Is.EqualTo(DiskBytes(s_disks[0])));
            Assert.That(File.Exists(Path.Combine(result.Folder, MediaArchiveImport.IndexFileName)), Is.True);
            Assert.That(result.Explanation, Does.Contain("1 row names no file").And.Contain("Disc106-ReptonTheLostRealmsD.ssd").And.Contain("13 releases"));
        }

        [Test]
        public void Provider_ListsTheImportOffline_SearchBrowseAndCopy()
        {
            MediaArchiveImportResult result = MediaArchiveImport.Import(BuildBbcZip(null), Archives(), null);
            ArchiveFolderProvider provider = new ArchiveFolderProvider();
            // A full folder path is a root too; the program's sources name the folder only.
            string root = result.Folder;

            provider.BuildIndex(root, null, null);
            MediaCatalogueItem[] hits = provider.Search(root, new MediaCatalogueQuery("killer gorilla", 0), null);
            MediaCatalogueFolder top = provider.Browse(root, string.Empty);
            MediaCatalogueFolder disc001 = provider.Browse(root, "001/");

            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].Publisher, Is.EqualTo("Micro Power Ltd. (Program Power), Beau Jolly"));
            Assert.That(hits[0].Details.Genres, Is.EqualTo(new[] { "Platformer" }));
            Assert.That(top.Folders.Length, Is.EqualTo(3), "001, 004 and 999");
            Assert.That(disc001.Files.Length, Is.EqualTo(10));
            Assert.That(provider.IndexCheckedAtUtc(root), Is.Not.Null, "the time of the import");

            string copy = Path.Combine(_temp, "Downloads", "Meteors.ssd");
            MediaCatalogueItem meteors = Find(provider.Search(root, new MediaCatalogueQuery("meteors", 0), null), "001/Disc001-Meteors.ssd")[0];
            provider.Download(meteors.SingleFile!, copy, null);
            Assert.That(File.ReadAllBytes(copy), Is.EqualTo(DiskBytes("001/Disc001-Meteors.ssd")));
            Assert.That(File.Exists(copy + ".part"), Is.False);

            // Forgetting the index keeps the import: it is read again from the folder.
            provider.InvalidateIndex(root);
            Assert.That(provider.Search(root, new MediaCatalogueQuery(string.Empty, 0), null).Length, Is.EqualTo(13));
        }

        [Test]
        public void Import_Again_LeavesTheFilesAndRewritesTheList()
        {
            string zip = BuildBbcZip(null);
            MediaArchiveImportResult first = MediaArchiveImport.Import(zip, Archives(), null);
            string disk = Path.Combine(first.Folder, "004", "Disc004-Mine.ssd");
            DateTime written = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(disk, written);

            MediaArchiveImportResult second = MediaArchiveImport.Import(zip, Archives(), null);

            Assert.That(second.Items.Length, Is.EqualTo(first.Items.Length));
            Assert.That(File.GetLastWriteTimeUtc(disk), Is.EqualTo(written), "a file already there with the right size is not written again");
        }

        [Test]
        public void Import_AMemberThatClimbsOut_IsRefusedAndNothingIsUnpacked()
        {
            string zip = Path.Combine(_temp, "Bad.zip");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                Add(z, "001/Good.ssd", new byte[] { 1, 2, 3 });
                Add(z, "../Evil.ssd", new byte[] { 4, 5, 6 });
            }

            Assert.Throws<InvalidDataException>(() => MediaArchiveImport.Import(zip, Archives(), null));
            Assert.That(Directory.Exists(Path.Combine(Archives(), "Bad")), Is.False, "every path is checked before the first file is written");
            Assert.That(File.Exists(Path.Combine(Archives(), "Evil.ssd")), Is.False);
        }

        [Test]
        public void Import_AZipWithNoTable_ListsEveryMediaFileByName()
        {
            string zip = Path.Combine(_temp, "Pack.zip");
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                Add(z, "Games/Elite (1984)(Acornsoft).ssd", new byte[] { 1 });
                Add(z, "Games/Revs (1984)(Acornsoft).dsd", new byte[] { 2 });
                Add(z, "readme.txt", Encoding.ASCII.GetBytes("Read me."));
            }

            MediaArchiveImportResult result = MediaArchiveImport.Import(zip, Archives(), null);

            Assert.That(result.TableMember, Is.Empty);
            Assert.That(result.Items.Length, Is.EqualTo(2), "the readme is not media");
            Assert.That(result.Items[0].Title, Is.EqualTo("Elite"));
            Assert.That(result.Items[0].Publisher, Is.EqualTo("Acornsoft"));
            Assert.That(result.Explanation, Does.Contain("no table"));
        }

        [Test]
        public void Import_NotAZip_SaysSo()
        {
            string notZip = Path.Combine(_temp, "BBCMicroDiscs.zip");
            File.WriteAllText(notZip, "<html>404 Not Found</html>");

            InvalidDataException ex = Assert.Throws<InvalidDataException>(() => MediaArchiveImport.Import(notZip, Archives(), null))!;

            Assert.That(ex.Message, Does.Contain("not a readable zip"));
        }

        [Test]
        public void AddImportedArchive_AddsItForEveryMachineOfThePlatform()
        {
            MediaArchiveImportResult result = MediaArchiveImport.Import(BuildBbcZip(null), Archives(), null);
            MediaCatalogueRegistry registry = MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_temp, "Cache"));
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_temp, "online-sources.json"));
            registry.UseUserSources(file);
            MediaCatalogueService service = new MediaCatalogueService(registry, typeof(FakeStorageMachine), Path.Combine(_temp, "Home"));
            string id = MediaCatalogueRegistry.MachineIdOf(typeof(FakeStorageMachine));
            MediaMetadata metadata = MediaMetadata.LoadShipped();
            metadata.SetPlatform(new MediaPlatform("Test Micro", new[] { id, "testmicro2" }, "6502", new Dictionary<string, string>()));
            service.Metadata = metadata;

            string[] machines = service.AddImportedArchive(result, ZipName);

            Assert.That(machines, Is.EqualTo(new[] { id, "testmicro2" }));
            OnlineSourcesFile saved = new OnlineSourcesFile(file.Path);
            saved.Load();
            Assert.That(saved.ForMachine("testmicro2").Length, Is.EqualTo(1));
            Assert.That(saved.ForMachine("testmicro2")[0].Site, Is.EqualTo(ArchiveFolderProvider.Id));
            Assert.That(saved.ForMachine("testmicro2")[0].Root, Is.EqualTo("BBCMicroDiscs"));
            bool listed = false;
            for (int i = 0; i < service.Sources.Count; i++)
            {
                listed |= service.Sources[i].SiteId == ArchiveFolderProvider.Id && service.Sources[i].Root == "BBCMicroDiscs";
            }
            Assert.That(listed, Is.True, "the machine has the archive at once, with no restart");
        }

        /// <summary>
        /// The real zip from bbcmicro.co.uk's Links page, downloaded by hand.
        /// </summary>
        /// <remarks>
        /// The numbers were counted separately from the same zip (built by the site 28 June
        /// 2026, 51 319 434 bytes) on 2026-11-01: 4 143 files, 4 559 table rows, 414 of them with
        /// no file, one file name the zip lacks, 4 144 releases on 4 141 disks. A newer zip from
        /// the site will differ. Run it by name:
        /// <code>
        /// dotnet test --filter Name=Import_TheRealBbcArchive -- TestRunParameters.Parameter(name="bbcArchiveZip", value="path to BBCMicroDiscs.zip")
        /// </code>
        /// </remarks>
        [Test]
        [Explicit("Unpacks the real 49 MB bbcmicro.co.uk archive, given as the bbcArchiveZip test-run parameter.")]
        public void Import_TheRealBbcArchive()
        {
            string? zip = TestContext.Parameters["bbcArchiveZip"];
            Assert.That(zip, Is.Not.Null.And.Not.Empty, "give the zip as the bbcArchiveZip test-run parameter");
            Assert.That(File.Exists(zip), Is.True, "no such file: " + zip);
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

            MediaArchiveImportResult result = MediaArchiveImport.Import(zip!, Archives(), null);

            TestContext.Progress.WriteLine("Import: " + clock.ElapsedMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms. " + result.Explanation);
            Assert.That(result.FilesUnpacked, Is.EqualTo(4143));
            Assert.That(result.TableMember, Is.EqualTo("index.html"));
            Assert.That(result.RowsWithoutFile, Is.EqualTo(414));
            Assert.That(result.MissingFiles, Is.EqualTo(new[] { "Disc106-ReptonTheLostRealmsD.ssd" }));
            Assert.That(result.ExtraFiles, Is.EqualTo(0));
            Assert.That(result.Items.Length, Is.EqualTo(4144));
            ArchiveFolderProvider provider = new ArchiveFolderProvider();
            MediaCatalogueItem[] elite = provider.Search(result.Folder, new MediaCatalogueQuery("elite", 0), null);
            Assert.That(elite.Length, Is.GreaterThan(0));
            TestContext.Progress.WriteLine("First Elite: " + elite[0].Title + " / " + elite[0].Publisher + " / " + elite[0].Year + " / " + elite[0].Category + " / " + elite[0].Path);
        }

        [Test]
        public void ReadHtmlRows_TakesHeaderAndDataCells_AndKeepsEscapedTagsAsText()
        {
            List<string[]> rows = MediaArchiveImport.ReadHtmlRows(
                "<table><tr><th>title</th><th>Notes</th></tr><TR><td>A  &amp;\n B</td><td>&lt;p&gt;x&lt;/p&gt; <b>bold</b></td></tr><tr><td>open cell<td>next</table>");

            Assert.That(rows.Count, Is.EqualTo(3));
            Assert.That(rows[0], Is.EqualTo(new[] { "title", "Notes" }));
            Assert.That(rows[1], Is.EqualTo(new[] { "A & B", "<p>x</p> bold" }));
            Assert.That(rows[2], Is.EqualTo(new[] { "open cell", "next" }), "cells and rows left open end at the next one");
        }

        private string Archives()
        {
            return Path.Combine(_temp, "Archives");
        }

        // The excerpt table as index.html, the readme, the 12 disks it names, and one more.
        private string BuildBbcZip(string? extraDisk)
        {
            string zip = Path.Combine(_temp, ZipName);
            string table = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "archive-bbcmicro-index-excerpt.html"));
            using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                for (int i = 0; i < s_disks.Length; i++)
                {
                    Add(z, s_disks[i], DiskBytes(s_disks[i]));
                }
                if (extraDisk != null)
                {
                    Add(z, extraDisk, DiskBytes(extraDisk));
                }
                Add(z, "readme.html", Encoding.UTF8.GetBytes("<html><body><h1>BBC Micro Archive</h1></body></html>"));
                Add(z, "index.html", Encoding.UTF8.GetBytes(table));
            }
            return zip;
        }

        private static byte[] DiskBytes(string member)
        {
            return Encoding.ASCII.GetBytes("disk " + member);
        }

        private static void Add(ZipArchive zip, string member, byte[] bytes)
        {
            ZipArchiveEntry entry = zip.CreateEntry(member);
            using Stream s = entry.Open();
            s.Write(bytes, 0, bytes.Length);
        }

        private static List<MediaCatalogueItem> Find(MediaCatalogueItem[] items, string path)
        {
            List<MediaCatalogueItem> found = new List<MediaCatalogueItem>();
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Path == path)
                {
                    found.Add(items[i]);
                }
            }
            return found;
        }
    }
}
