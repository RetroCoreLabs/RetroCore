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

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Media.Catalogue.Providers;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The service and the pieces it is built from: the registry reading the shipped sources,
    /// the slot matcher reading the machine's own slot declarations, the zip extractor, the
    /// download cache and the mount routes. The RetroCore root is pointed at a temp folder so the
    /// writable-disk copy lands somewhere the test can look.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class MediaCatalogueServiceTests
    {
        private const string DragonRoot = "downloads/Software/Dragon";

        private string _tempRoot = string.Empty;

        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        private FakeTransport _transport = new FakeTransport();

        private MediaCatalogueRegistry _registry = new MediaCatalogueRegistry();

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreMediaCatalogueTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_tempRoot, _tempRoot);

            _transport = new FakeTransport();
            _registry = MediaCatalogueRegistry.CreateDefault(_transport, Path.Combine(_tempRoot, "Cache"));
            ShippedOnlineSources shipped = TestShippedSources.For(typeof(FakeStorageMachine), FakeStorageMachine.DragonSource);
            shipped.Add(nameof(MachineWithTypoSite), new MediaSourceDeclaration("worldofdragn", "downloads/Software/Dragon", string.Empty));
            _registry.UseShippedSources(shipped);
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

        // ── Registry ─────────────────────────────────────────────────────────

        [Test]
        public void Registry_ReadsTheMachineAttribute_AndPairsItWithTheProvider()
        {
            List<string> unknown = new List<string>();

            MediaCatalogueSource[] sources = _registry.GetSourcesFor(typeof(FakeStorageMachine), unknown);

            Assert.That(sources.Length, Is.EqualTo(1));
            Assert.That(sources[0].Provider.SiteId, Is.EqualTo(WorldOfDragonProvider.Id));
            Assert.That(sources[0].Root, Is.EqualTo(DragonRoot));
            Assert.That(sources[0].Declaration.Description, Is.EqualTo("Test root"));
            Assert.That(unknown.Count, Is.EqualTo(0));
            Assert.That(_registry.DeclaresSources(typeof(FakeStorageMachine)), Is.True);
        }

        [Test]
        public void Registry_UnknownSiteId_IsReportedNotDropped()
        {
            List<string> unknown = new List<string>();

            MediaCatalogueSource[] sources = _registry.GetSourcesFor(typeof(MachineWithTypoSite), unknown);

            Assert.That(sources.Length, Is.EqualTo(0));
            Assert.That(unknown, Is.EqualTo(new[] { "worldofdragn" }));
        }

        [Test]
        public void Registry_MachineWithoutAttribute_HasNoSources()
        {
            Assert.That(_registry.DeclaresSources(typeof(string)), Is.False);
            Assert.That(_registry.GetSourcesFor(typeof(string), null).Length, Is.EqualTo(0));
        }

        // ── Slot matcher ─────────────────────────────────────────────────────

        [Test]
        public void Matcher_CasGoesToTheTapeSlot_DskToTheFirstFreeFloppyUnit()
        {
            FakeStorageMachine machine = new FakeStorageMachine();

            MediaMountTarget[] tape = MediaSlotMatcher.FindTargets(machine, "cas");
            Assert.That(tape.Length, Is.EqualTo(1));
            Assert.That(tape[0].Kind, Is.EqualTo(MediaMountKind.StorageSlot));
            Assert.That(tape[0].SlotId, Is.EqualTo("tape"));
            Assert.That(tape[0].MediaCategory, Is.EqualTo(MachineMediaType.Tapes));
            Assert.That(tape[0].ToDisplayString(), Is.EqualTo("tape:0"));

            machine.MountFile("disk", 0, "already.dsk", false);
            MediaMountTarget[] disk = MediaSlotMatcher.FindTargets(machine, "dsk");
            Assert.That(disk.Length, Is.EqualTo(1));
            Assert.That(disk[0].Unit, Is.EqualTo(1), "unit 0 is taken");

            Assert.That(MediaSlotMatcher.FindTargets(machine, "wav").Length, Is.EqualTo(0));
            Assert.That(MediaSlotMatcher.AcceptedExtensions(machine), Is.EqualTo(new[] { "cas", "dsk", "vdk" }));
        }

        // ── Zip extractor ────────────────────────────────────────────────────

        [Test]
        public void Extractor_UnpacksOnlyWantedMembers_FlattenedBesideTheZip()
        {
            string zipPath = Path.Combine(_tempRoot, "Game (1987)(Pub).zip");
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                AddEntry(zip, "GAME/GAME.DSK", new byte[] { 1, 2, 3 });
                AddEntry(zip, "GAME/README.TXT", new byte[] { 65 });
                AddEntry(zip, "GAME/side2.dsk", new byte[] { 4 });
            }

            Assert.That(MediaArchiveExtractor.ListMembers(zipPath, new[] { "dsk" }), Is.EqualTo(new[] { "GAME/GAME.DSK", "GAME/side2.dsk" }));

            string[] paths = MediaArchiveExtractor.Extract(zipPath, new[] { "dsk" });

            string folder = Path.Combine(_tempRoot, "Game (1987)(Pub)");
            Assert.That(paths, Is.EqualTo(new[] { Path.Combine(folder, "GAME.DSK"), Path.Combine(folder, "side2.dsk") }));
            Assert.That(File.ReadAllBytes(paths[0]), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(File.Exists(Path.Combine(folder, "README.TXT")), Is.False);
        }

        [Test]
        public void Extractor_Gzip_UnpacksItsOneFileBesideIt_AndOnlyWhenWanted()
        {
            byte[] image = new byte[70000];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = (byte)(i * 7);
            }
            string gzPath = Path.Combine(_tempRoot, "Game (1984)(Pub).d64.gz");
            WriteGzip(gzPath, image);

            Assert.That(MediaArchiveExtractor.IsArchive(gzPath), Is.True);
            Assert.That(MediaArchiveExtractor.ListMembers(gzPath, new[] { "d64" }), Is.EqualTo(new[] { "Game (1984)(Pub).d64" }));
            Assert.That(MediaArchiveExtractor.ListMembers(gzPath, new[] { "prg" }), Is.Empty);
            Assert.That(MediaArchiveExtractor.Extract(gzPath, new[] { "prg" }), Is.Empty, "a gzip of a d64 gives a machine without d64 nothing");
            Assert.That(File.Exists(Path.Combine(_tempRoot, "Game (1984)(Pub).d64")), Is.False, "nothing unpacked for a machine that cannot take it");

            string[] paths = MediaArchiveExtractor.Extract(gzPath, new[] { "d64", "prg" });

            string expected = Path.Combine(_tempRoot, "Game (1984)(Pub).d64");
            Assert.That(paths, Is.EqualTo(new[] { expected }));
            Assert.That(File.ReadAllBytes(expected), Is.EqualTo(image));
            Assert.That(File.Exists(expected + ".part"), Is.False, "the part file is renamed when complete");

            // Already there with the length the gzip trailer gives: not written again.
            DateTime written = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(expected, written);
            Assert.That(MediaArchiveExtractor.Extract(gzPath, new[] { "d64" }), Is.EqualTo(new[] { expected }));
            Assert.That(File.GetLastWriteTimeUtc(expected), Is.EqualTo(written));

            // A short file left by an earlier crash is not taken as done.
            File.WriteAllBytes(expected, new byte[] { 9 });
            MediaArchiveExtractor.Extract(gzPath, new[] { "d64" });
            Assert.That(File.ReadAllBytes(expected), Is.EqualTo(image));
        }

        [Test]
        public void Extractor_MediaExtensionOf_LooksInsideAGzip()
        {
            Assert.That(MediaArchiveExtractor.MediaExtensionOf("Game.d64.gz"), Is.EqualTo("d64"));
            Assert.That(MediaArchiveExtractor.MediaExtensionOf("my-sun2-disk.img.GZ"), Is.EqualTo("img"));
            Assert.That(MediaArchiveExtractor.MediaExtensionOf("Game.D64"), Is.EqualTo("d64"));
            Assert.That(MediaArchiveExtractor.MediaExtensionOf("sources.tar.gz"), Is.EqualTo("tar"), "a tar is not unpacked, and no machine takes one");
            Assert.That(MediaArchiveExtractor.MediaExtensionOf("README.gz"), Is.EqualTo(string.Empty));
            Assert.That(MediaArchiveExtractor.IsArchive("Game.zip"), Is.True);
            Assert.That(MediaArchiveExtractor.IsArchive("Game.d64"), Is.False);
            Assert.That(MediaArchiveExtractor.GzipMemberName("c64/games/Game.d64.gz"), Is.EqualTo("Game.d64"));
        }

        // ── Service ──────────────────────────────────────────────────────────

        [Test]
        public void Service_LocalPath_KeepsTheSiteFolderStructureUnderDownloads()
        {
            MediaCatalogueService service = NewService();
            MediaCatalogueFile file = CasFile();

            string local = service.LocalPathFor(file);

            string expected = Path.Combine(_tempRoot, "Home", "Downloads", "worldofdragon",
                "downloads", "Software", "Dragon", "Dragon Data Ltd", "Monsters & Magic", "Monsters & Magic (1983)(Dragon Data Ltd)[!].cas");
            Assert.That(local, Is.EqualTo(expected));
            Assert.That(service.IsDownloaded(file), Is.False);
        }

        [Test]
        public void Service_Download_FetchesOnce_ThenReusesTheFileWhenTheSizeMatches()
        {
            MediaCatalogueService service = NewService();
            MediaCatalogueFile file = CasFile();
            _transport.OnGet(file.DownloadUrl, new byte[file.SizeBytes]);

            string local1 = service.Download(file, null);
            string local2 = service.Download(file, null);

            Assert.That(local1, Is.EqualTo(local2));
            Assert.That(File.Exists(local1), Is.True);
            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1), "second call must not fetch again");
            Assert.That(service.IsDownloaded(file), Is.True);
        }

        [Test]
        public void Service_Download_WrongSizeOnDisk_IsFetchedAgain()
        {
            MediaCatalogueService service = NewService();
            MediaCatalogueFile file = CasFile();
            string local = service.LocalPathFor(file);
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            File.WriteAllBytes(local, new byte[3]);
            _transport.OnGet(file.DownloadUrl, new byte[file.SizeBytes]);

            service.Download(file, null);

            Assert.That(_transport.FetchedUrls.Count, Is.EqualTo(1));
            Assert.That(new FileInfo(local).Length, Is.EqualTo(file.SizeBytes));
        }

        [Test]
        public void Service_MountTape_UsesTheDownloadInPlace()
        {
            MediaCatalogueService service = NewService();
            FakeStorageMachine machine = new FakeStorageMachine();
            string local = WriteLocal(service, CasFile(), 10);
            MediaMountTarget[] targets = service.TargetsFor(machine, local);
            Assert.That(targets.Length, Is.EqualTo(1));

            bool ok = service.Mount(machine, local, targets[0], readOnly: false, invoke: null, out string mountedPath);

            Assert.That(ok, Is.True);
            Assert.That(mountedPath, Is.EqualTo(local));
            Assert.That(machine.Mounts, Is.EqualTo(new[] { "tape:0=" + local }));
        }

        [Test]
        public void Service_MountWritableDisk_CopiesIntoTheMachinesDiskFolderFirst()
        {
            MediaCatalogueService service = NewService();
            FakeStorageMachine machine = new FakeStorageMachine();
            MediaCatalogueFile dsk = new MediaCatalogueFile(WorldOfDragonProvider.Id, DragonRoot + "/Pub/Game/Game.dsk", "Game.dsk", 7, null, "https://example.invalid/Game.dsk");
            string local = WriteLocal(service, dsk, 7);
            MediaMountTarget[] targets = service.TargetsFor(machine, local);

            bool ok = service.Mount(machine, local, targets[0], readOnly: false, invoke: null, out string mountedPath);

            Assert.That(ok, Is.True);
            string expectedCopy = Path.Combine(RetroCorePaths.GetDeclaredMediaPath(typeof(FakeStorageMachine), MachineMediaType.Disks), "Game.dsk");
            Assert.That(mountedPath, Is.EqualTo(expectedCopy));
            Assert.That(File.Exists(expectedCopy), Is.True);
            Assert.That(File.Exists(local), Is.True, "the download stays as it came");
            Assert.That(machine.LastReadOnly, Is.False);

            // A second writable mount keeps the user's working copy rather than resetting it.
            File.WriteAllBytes(expectedCopy, new byte[] { 9 });
            service.Mount(machine, local, targets[0], readOnly: false, invoke: null, out _);
            Assert.That(File.ReadAllBytes(expectedCopy), Is.EqualTo(new byte[] { 9 }));
        }

        [Test]
        public void Service_MountReadOnlyDisk_UsesTheDownloadInPlace()
        {
            MediaCatalogueService service = NewService();
            FakeStorageMachine machine = new FakeStorageMachine();
            MediaCatalogueFile dsk = new MediaCatalogueFile(WorldOfDragonProvider.Id, DragonRoot + "/Pub/Game/Game.dsk", "Game.dsk", 7, null, "https://example.invalid/Game.dsk");
            string local = WriteLocal(service, dsk, 7);

            bool ok = service.Mount(machine, local, service.TargetsFor(machine, local)[0], readOnly: true, invoke: null, out string mountedPath);

            Assert.That(ok, Is.True);
            Assert.That(mountedPath, Is.EqualTo(local));
            Assert.That(machine.LastReadOnly, Is.True);
        }

        [Test]
        public void Service_Mount_RunsThroughTheInvokeDelegateWhenGiven()
        {
            MediaCatalogueService service = NewService();
            FakeStorageMachine machine = new FakeStorageMachine();
            string local = WriteLocal(service, CasFile(), 10);
            int invoked = 0;

            bool ok = service.Mount(machine, local, service.TargetsFor(machine, local)[0], readOnly: true,
                invoke: action => { invoked++; action(); }, out _);

            Assert.That(ok, Is.True);
            Assert.That(invoked, Is.EqualTo(1));
            Assert.That(machine.Mounts.Count, Is.EqualTo(1));
        }

        [Test]
        public void Service_MountableCandidates_ZipYieldsOnlyMembersTheMachineAccepts()
        {
            MediaCatalogueService service = NewService();
            FakeStorageMachine machine = new FakeStorageMachine();
            string zipPath = Path.Combine(service.DownloadsRoot, "worldofdragon", "Game.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(zipPath)!);
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                AddEntry(zip, "Game.dsk", new byte[] { 1 });
                AddEntry(zip, "Game.wav", new byte[] { 2 });
                AddEntry(zip, "Game.cas", new byte[] { 3 });
            }

            string[] candidates = service.MountableCandidates(machine, zipPath);

            Assert.That(candidates.Length, Is.EqualTo(2));
            Assert.That(Path.GetFileName(candidates[0]), Is.EqualTo("Game.dsk"));
            Assert.That(Path.GetFileName(candidates[1]), Is.EqualTo("Game.cas"));
            Assert.That(service.MountableCandidates(machine, Path.Combine(_tempRoot, "x.wav")).Length, Is.EqualTo(0));
        }

        [Test]
        public void Service_MountableCandidates_GzipYieldsTheFileInsideWhenTheMachineTakesIt()
        {
            MediaCatalogueService service = NewService();
            FakeStorageMachine machine = new FakeStorageMachine();
            string folder = Path.Combine(service.DownloadsRoot, "folderindex");
            Directory.CreateDirectory(folder);
            string dskGz = Path.Combine(folder, "Game.dsk.gz");
            string wavGz = Path.Combine(folder, "Game.wav.gz");
            WriteGzip(dskGz, new byte[] { 1, 2, 3 });
            WriteGzip(wavGz, new byte[] { 4 });

            string[] candidates = service.MountableCandidates(machine, dskGz);

            Assert.That(candidates, Is.EqualTo(new[] { Path.Combine(folder, "Game.dsk") }));
            Assert.That(File.ReadAllBytes(candidates[0]), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(service.MountableCandidates(machine, wavGz), Is.Empty, "the machine has no slot for a wav");

            MediaPickRequest drive = new MediaPickRequest(MachineMediaType.Disks, new[] { "dsk" }, "drive");
            Assert.That(service.MountableCandidates(dskGz, drive), Is.EqualTo(new[] { Path.Combine(folder, "Game.dsk") }));
            Assert.That(service.MountableCandidates(wavGz, drive), Is.Empty);
        }

        [Test]
        public void Service_Search_MergesAcrossSources_AndRefreshDropsTheIndex()
        {
            _transport.OnListing(DragonRoot, "{\"files\":{\"Pub\":{\"basename\":\"Pub\",\"is_dir\":true,\"url_path\":\"" + DragonRoot + "/Pub\"}}}");
            _transport.OnListing(DragonRoot + "/Pub", "{\"files\":{\"Game\":{\"basename\":\"Game\",\"is_dir\":true,\"url_path\":\"" + DragonRoot + "/Pub/Game\"}}}");
            MediaCatalogueService service = NewService();

            MediaCatalogueItem[] hits = service.Search(new MediaCatalogueQuery("game", 0), null, null);
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(hits[0].Publisher, Is.EqualTo("Pub"));
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(2));

            service.Search(new MediaCatalogueQuery("game", 0), null, null);
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(2), "answered from the index");

            service.RefreshIndexes();
            service.Search(new MediaCatalogueQuery("game", 0), null, null);
            Assert.That(_transport.PostedForms.Count, Is.EqualTo(4), "walked again after refresh");
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private MediaCatalogueService NewService()
        {
            return new MediaCatalogueService(_registry, typeof(FakeStorageMachine), Path.Combine(_tempRoot, "Home"));
        }

        private static MediaCatalogueFile CasFile()
        {
            return new MediaCatalogueFile(WorldOfDragonProvider.Id,
                DragonRoot + "/Dragon Data Ltd/Monsters & Magic/Monsters & Magic (1983)(Dragon Data Ltd)[!].cas",
                "Monsters & Magic (1983)(Dragon Data Ltd)[!].cas", 10, null, "https://example.invalid/monsters.cas");
        }

        private static string WriteLocal(MediaCatalogueService service, MediaCatalogueFile file, int bytes)
        {
            string local = service.LocalPathFor(file);
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            File.WriteAllBytes(local, new byte[bytes]);
            return local;
        }

        private static void WriteGzip(string path, byte[] bytes)
        {
            using (FileStream file = File.Create(path))
            using (GZipStream gzip = new GZipStream(file, CompressionLevel.Optimal))
            {
                gzip.Write(bytes, 0, bytes.Length);
            }
        }

        private static void AddEntry(ZipArchive zip, string name, byte[] bytes)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name);
            using Stream s = entry.Open();
            s.Write(bytes, 0, bytes.Length);
        }

        /// <summary>A machine whose entry in the test list names a site that does not exist.</summary>
        private sealed class MachineWithTypoSite
        {
        }
    }
}
