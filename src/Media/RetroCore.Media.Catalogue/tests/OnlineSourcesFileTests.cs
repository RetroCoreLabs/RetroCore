//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Media;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Paths;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The user's <c>Media/online-sources.json</c>: read, written, and laid over the shipped
    /// sources by the registry; and the shipped list itself (<see cref="ShippedOnlineSources"/>).
    /// Sites come and go, so a user can add one or switch a shipped one off without a rebuild.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class OnlineSourcesFileTests
    {
        private string _tempRoot = string.Empty;

        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreOnlineSourcesTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_tempRoot, _tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            _savedRoot?.Dispose();
            _savedRoot = null;
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        [Test]
        public void DefaultPath_IsMediaOnlineSourcesUnderTheRoot_AndAMissingFileIsEmpty()
        {
            Assert.That(OnlineSourcesFile.DefaultPath(), Is.EqualTo(Path.Combine(_tempRoot, "Media", "online-sources.json")));

            OnlineSourcesFile file = OnlineSourcesFile.LoadDefault();

            Assert.That(file.Entries.Count, Is.EqualTo(0));
            Assert.That(file.LoadError, Is.Null);
        }

        [Test]
        public void SaveThenLoad_KeepsEveryEntry_AndTheFileIsReadableByHand()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "Media", "online-sources.json"));
            file.Put(new OnlineSourcesFile.Entry("zxspectrum48", "internetarchive", "collection:zx_spectrum_library_games", "Spectrum games", true));
            file.Put(new OnlineSourcesFile.Entry("c64", "internetarchive", "collection:softwarelibrary_c64", string.Empty, false));

            file.Save();
            string text = File.ReadAllText(file.Path);
            OnlineSourcesFile again = new OnlineSourcesFile(file.Path);
            again.Load();

            Assert.That(text, Does.Contain("\"machine\": \"zxspectrum48\""), "indented JSON a person can edit");
            Assert.That(again.Entries.Count, Is.EqualTo(2));
            Assert.That(again.Entries[0].Root, Is.EqualTo("collection:zx_spectrum_library_games"));
            Assert.That(again.Entries[0].Enabled, Is.True);
            Assert.That(again.Entries[1].Enabled, Is.False);
            Assert.That(again.LoadError, Is.Null);
        }

        [Test]
        public void Put_ReplacesTheEntryWithTheSameMachineSiteAndRoot_AndRemoveDropsIt()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "x.json"));
            file.Put(new OnlineSourcesFile.Entry("c64", "internetarchive", "collection:a", "first", true));
            file.Put(new OnlineSourcesFile.Entry("C64", "InternetArchive", "COLLECTION:A", "second", true));

            Assert.That(file.Entries.Count, Is.EqualTo(1), "same key, any case");
            Assert.That(file.Entries[0].Description, Is.EqualTo("second"));
            Assert.That(file.Remove("c64", "internetarchive", "collection:a"), Is.True);
            Assert.That(file.Remove("c64", "internetarchive", "collection:a"), Is.False);
            Assert.That(file.Entries.Count, Is.EqualTo(0));
        }

        [Test]
        public void Load_DamagedFile_ReportsTheErrorAndKeepsNothing()
        {
            string path = Path.Combine(_tempRoot, "bad.json");
            File.WriteAllText(path, "{ \"sources\": [ { \"machine\": \"c64\" } ] }");
            OnlineSourcesFile file = new OnlineSourcesFile(path);

            file.Load();

            Assert.That(file.Entries.Count, Is.EqualTo(0));
            Assert.That(file.LoadError, Does.Contain("Entry 1"));

            File.WriteAllText(path, "not json at all");
            file.Load();
            Assert.That(file.Entries.Count, Is.EqualTo(0));
            Assert.That(file.LoadError, Is.Not.Null);
        }

        [Test]
        public void Registry_AddsTheUsersSources_ToTheShippedOnes()
        {
            // The test list gives FakeStorageMachine one World of Dragon source; it has no [Machine]
            // attribute, so its id in the file is the class name.
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "x.json"));
            file.Put(new OnlineSourcesFile.Entry(nameof(FakeStorageMachine), "internetarchive", "collection:softwarelibrary_coco2", "CoCo on the archive", true));
            file.Put(new OnlineSourcesFile.Entry(OnlineSourcesFile.AnyMachine, "bbcmicro", "games", "for every machine", true));
            file.Put(new OnlineSourcesFile.Entry("someothermachine", "internetarchive", "collection:other", string.Empty, true));
            MediaCatalogueRegistry registry = TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_tempRoot, "Cache")));
            registry.UseUserSources(file);

            List<string> unknown = new List<string>();
            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(FakeStorageMachine), unknown);

            Assert.That(sources.Length, Is.EqualTo(3), "the shipped one, the machine's own entry and the * entry; not the other machine's");
            Assert.That(sources[0].Origin, Is.EqualTo(MediaCatalogueSourceOrigin.BuiltIn));
            Assert.That(sources[0].SiteId, Is.EqualTo(WorldOfDragonProvider.Id));
            Assert.That(sources[1].Origin, Is.EqualTo(MediaCatalogueSourceOrigin.UserFile));
            Assert.That(sources[1].Root, Is.EqualTo("collection:softwarelibrary_coco2"));
            Assert.That(sources[1].Declaration.Description, Is.EqualTo("CoCo on the archive"));
            Assert.That(sources[2].SiteId, Is.EqualTo(BbcMicroProvider.Id));
            Assert.That(unknown.Count, Is.EqualTo(0));
        }

        [Test]
        public void Registry_ADisabledEntry_SwitchesOffTheShippedDeclaration()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "x.json"));
            file.Put(new OnlineSourcesFile.Entry(nameof(FakeStorageMachine), WorldOfDragonProvider.Id, "downloads/Software/Dragon", string.Empty, false));
            MediaCatalogueRegistry registry = TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_tempRoot, "Cache")));
            registry.UseUserSources(file);

            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(FakeStorageMachine), null);

            Assert.That(sources.Length, Is.EqualTo(0), "the only shipped source is switched off");
        }

        [Test]
        public void Registry_AnEntryForAnUnknownSite_IsReportedNotUsed()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "x.json"));
            file.Put(new OnlineSourcesFile.Entry(OnlineSourcesFile.AnyMachine, "nosuchsite", "x", string.Empty, true));
            MediaCatalogueRegistry registry = TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_tempRoot, "Cache")));
            registry.UseUserSources(file);

            List<string> unknown = new List<string>();
            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(FakeStorageMachine), unknown);

            Assert.That(sources.Length, Is.EqualTo(1), "only the shipped one");
            Assert.That(unknown, Is.EqualTo(new[] { "nosuchsite" }));
        }

        [Test]
        public void Registry_AUserEntryEqualToAShippedOne_IsNotListedTwice()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "x.json"));
            file.Put(new OnlineSourcesFile.Entry(nameof(FakeStorageMachine), WorldOfDragonProvider.Id, "downloads/Software/Dragon", "same again", true));
            MediaCatalogueRegistry registry = TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_tempRoot, "Cache")));
            registry.UseUserSources(file);

            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(FakeStorageMachine), null);

            Assert.That(sources.Length, Is.EqualTo(1));
            Assert.That(sources[0].Origin, Is.EqualTo(MediaCatalogueSourceOrigin.BuiltIn));
        }

        [Test]
        public void SaveThenLoad_KeepsTheParams_AsAJsonObject()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "Media", "online-sources.json"));
            Dictionary<string, string> values = new Dictionary<string, string> { { "index", "site_files.txt" }, { "prefix", "images/games" } };
            file.Put(new OnlineSourcesFile.Entry("appleiie", "folderindex", "https://mirrors.apple2.org.za/ftp.apple.asimov.net/", "Asimov mirror", true, values));
            file.Put(new OnlineSourcesFile.Entry("appleiie", "internetarchive", "collection:wozaday", "no params", true));
            file.Save();

            string text = File.ReadAllText(file.Path);
            Assert.That(text, Does.Contain("\"params\""));
            Assert.That(text, Does.Contain("\"index\": \"site_files.txt\""));
            OnlineSourcesFile again = new OnlineSourcesFile(file.Path);
            again.Load();
            Assert.That(again.Entries.Count, Is.EqualTo(2));
            Assert.That(again.Entries[0].Parameters.Count, Is.EqualTo(2));
            Assert.That(again.Entries[0].Parameters["INDEX"], Is.EqualTo("site_files.txt"), "names are matched without regard to case");
            Assert.That(again.Entries[0].ParameterPairs(), Is.EquivalentTo(new[] { "index=site_files.txt", "prefix=images/games" }));
            Assert.That(again.Entries[1].Parameters.Count, Is.EqualTo(0), "an entry without params reads as none");
        }

        [Test]
        public void Registry_ParamsForASiteThatTakesNone_AreReported_AndTheSourceLeftOut()
        {
            OnlineSourcesFile file = new OnlineSourcesFile(Path.Combine(_tempRoot, "x.json"));
            Dictionary<string, string> values = new Dictionary<string, string> { { "index", "x" } };
            file.Put(new OnlineSourcesFile.Entry(nameof(FakeStorageMachine), "internetarchive", "collection:softwarelibrary_coco2", "with a stray param", true, values));
            MediaCatalogueRegistry registry = TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_tempRoot, "Cache")));
            registry.UseUserSources(file);

            List<string> problems = new List<string>();
            MediaCatalogueSource[] sources = registry.GetSourcesFor(typeof(FakeStorageMachine), problems);

            Assert.That(sources.Length, Is.EqualTo(1), "only the shipped World of Dragon; the mistyped entry is not used");
            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.StartWith("internetarchive: ").And.Contains("index"));
        }

        [Test]
        public void ShippedList_Parse_GivesEveryMachineInAGroupEverySource_WithItsParams()
        {
            const string json = "{ \"version\": 1, \"groups\": [ { \"name\": \"Two\", \"machines\": [ \"a\", \"B\" ], \"sources\": ["
                + " { \"site\": \"folderindex\", \"root\": \"https://example.org/files/\", \"description\": \"d\","
                + " \"params\": { \"index\": \"site_files.txt\", \"Prefix\": \"images/games\" }, \"about\": \"why\" },"
                + " { \"site\": \"internetarchive\", \"root\": \"collection:x\" } ] } ] }";

            ShippedOnlineSources list = ShippedOnlineSources.Parse(json);

            Assert.That(list.GroupNames, Is.EqualTo(new[] { "Two" }));
            Assert.That(list.MachineIds, Is.EqualTo(new[] { "a", "B" }));
            MediaSourceDeclaration[] b = list.ForMachine("b");
            Assert.That(b.Length, Is.EqualTo(2), "every machine in the group gets every source; the id is matched without regard to case");
            Assert.That(b[0].SiteId, Is.EqualTo("folderindex"));
            Assert.That(b[0].Description, Is.EqualTo("d"));
            Assert.That(b[0].Parameters["prefix"], Is.EqualTo("images/games"), "a param name is matched without regard to case");
            Assert.That(b[0].About, Is.EqualTo("why"));
            Assert.That(b[1].Parameters.Count, Is.EqualTo(0), "a source without params has none");
            Assert.That(list.ForMachine("c").Length, Is.EqualTo(0));
            Assert.That(list.Names("A"), Is.True);
        }

        [Test]
        public void ShippedList_Parse_RefusesASourceWithoutARoot_AndTextWithoutGroups()
        {
            Assert.Throws<InvalidDataException>(() => ShippedOnlineSources.Parse("{ \"groups\": [ { \"name\": \"g\", \"machines\": [ \"a\" ], \"sources\": [ { \"site\": \"x\" } ] } ] }"));
            Assert.Throws<InvalidDataException>(() => ShippedOnlineSources.Parse("{ \"version\": 1 }"));
            Assert.Throws<InvalidDataException>(() => ShippedOnlineSources.Parse("not json"));
        }

        [Test]
        public void ShippedList_TheFileInThePackage_Loads()
        {
            // 13 groups and 91 machine-source pairs when the [OnlineMediaSource] attributes moved
            // into the file on 2026-11-01; later the same day 14 and 141: six Asimov branches for
            // the seven Apple II models (42), IRATA and VTDA for the three PC/AT models (6), and a
            // new PC/XT group with the same two (2). Then 15 and 144: the zimmers mirror for
            // the C64 and the C128 (2), and a new Sun-2/120 group with the NetBSD disk and the
            // bitsavers SunOS 3.5 tapes (2). Then 152: Stairway to Hell's disk list for the five
            // BBC Micro models (5) and the SidecarTridge floppy database for the two Atari ST
            // models (2), both read by the list page shape. Then 155 (2026-11-02): the archive
            // items for MINIX, IBM PC Xenix, SCO Xenix and QNX for the three PC/AT models (3).
            // Counted 2026-12-26: the file held 160 while this pin still said 155 (five pairs
            // had been added without moving it; which five was not looked up). Then 161: the
            // geos/c128 folder of the zimmers mirror for the C128 (1).
            // Then 160 (2026-11-08): the fourth PC/AT model, pcat486-cs4031, joined the IBM PC/AT
            // group, which has five sources (5). That change did not move this number, so this
            // test failed from that day until 2026-12-26.
            // Then 151 (2026-12-30): the machine appleii, an Apple ][+ under another name, left the list with
            // its ten sources.
            // Then 157: the ZX Spectrum +2 and the ZX Spectrum 16K came, each with the three sources of the
            // ZX Spectrum group.
            // Then 163: the ZX Spectrum +2A and the ZX Spectrum +3 came, each with the same three sources.
            // The per-machine tests in each machine package pin the sources one by one.
            ShippedOnlineSources shipped = ShippedOnlineSources.LoadShipped();
            int pairs = 0;
            for (int i = 0; i < shipped.MachineIds.Count; i++)
            {
                pairs += shipped.ForMachine(shipped.MachineIds[i]).Length;
            }

            Assert.That(shipped.GroupNames.Count, Is.EqualTo(15));
            Assert.That(pairs, Is.EqualTo(163));
            Assert.That(ShippedOnlineSources.LoadShipped(), Is.SameAs(shipped), "read once per process");
            MediaSourceDeclaration[] dragon = shipped.ForMachine("dragon32");
            Assert.That(dragon.Length, Is.GreaterThan(0));
            Assert.That(dragon[0].SiteId, Is.EqualTo(WorldOfDragonProvider.Id));
        }

        [Test]
        public void MachineIdOf_IsTheMachineAttributeId_OrTheClassName()
        {
            Assert.That(MediaCatalogueRegistry.MachineIdOf(typeof(FakeStorageMachine)), Is.EqualTo(nameof(FakeStorageMachine)));
        }
    }
}
