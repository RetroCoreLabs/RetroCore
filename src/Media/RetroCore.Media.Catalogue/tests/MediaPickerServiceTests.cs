//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Media.Catalogue.Tests.Fakes;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// The service side of the media picker (the window with a This-computer tab and an Online tab
    /// that opens from a Storage or Cartridge row): what a row takes, the local file list, the
    /// recent list, the copy made before a writable mount, and keeping a file in the machine's own
    /// media folder. The RetroCore root is pointed at a temp folder, so no test touches the user's
    /// real media folders.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class MediaPickerServiceTests
    {
        private string _tempRoot = string.Empty;

        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        private MediaCatalogueRegistry _registry = new MediaCatalogueRegistry();

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCoreMediaPickerTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_tempRoot, _tempRoot);
            _registry = TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(new FakeTransport(), Path.Combine(_tempRoot, "Cache")));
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

        // ── MediaTypeMap: what an extension means for one machine ────────────

        [Test]
        public void TypeMap_FromMachine_ClassifiesByTheMachinesOwnSlots()
        {
            MediaTypeMap map = MediaTypeMap.FromMachine(new FakeStorageMachine());

            Assert.That(map.Count, Is.EqualTo(3), ".cas, .dsk and .vdk");
            Assert.That(map.TryClassify(new[] { "cas" }, out MachineMediaType tape), Is.True);
            Assert.That(tape, Is.EqualTo(MachineMediaType.Tapes));
            Assert.That(map.TryClassify(new[] { "jpg", "VDK" }, out MachineMediaType disk), Is.True, "the first extension the machine takes decides, any case");
            Assert.That(disk, Is.EqualTo(MachineMediaType.Disks));
            Assert.That(map.TryClassify(new[] { "rom" }, out _), Is.False, "this machine has no cartridge port");
            Assert.That(map.TryClassify(null, out _), Is.False, "not looked at yet");
            Assert.That(map.TryClassify(Array.Empty<string>(), out _), Is.False, "looked at, nothing mountable");
            Assert.That(MediaTypeMap.IsArchiveOnly(new[] { "zip" }), Is.True);
            Assert.That(MediaTypeMap.IsArchiveOnly(new[] { "zip", "cas" }), Is.False);
            Assert.That(MediaTypeMap.IsArchiveOnly(null), Is.False);
            Assert.That(MediaTypeMap.Label(MachineMediaType.Cartridges), Is.EqualTo("Cartridge"));
            Assert.That(MediaTypeMap.Label(MachineMediaType.HardDisks), Is.EqualTo("Hard disk"));
        }

        [Test]
        public void Request_ForSlotWithMachine_CarriesTheTypeMap()
        {
            FakeStorageMachine machine = new FakeStorageMachine();
            StorageSlotDescriptor tape = machine.GetStorageSlots()[0];

            MediaPickRequest withMap = MediaPickRequest.ForSlot(machine, tape, 0);
            MediaPickRequest without = MediaPickRequest.ForSlot(tape, 0);

            Assert.That(withMap.TypeMap, Is.Not.Null);
            Assert.That(withMap.TypeMap!.TryClassify(new[] { "dsk" }, out MachineMediaType kind), Is.True, "the map knows the other slots too");
            Assert.That(kind, Is.EqualTo(MachineMediaType.Disks));
            Assert.That(withMap.Category, Is.EqualTo(MachineMediaType.Tapes));
            Assert.That(without.TypeMap, Is.Null);
        }

        [Test]
        public void Request_ForSlotWithMachine_AsksTheMachineWhetherADriveReadsEachFile()
        {
            // The request carries the machine's own verdict on a file, so a picker can grey an image
            // the drive cannot read (an 800K disk for a 400K drive) before the user chooses it.
            FakeStorageMachine machine = new FakeStorageMachine();
            StorageSlotDescriptor disk = machine.GetStorageSlots()[1];
            StorageSlotDescriptor tape = machine.GetStorageSlots()[0];

            MediaPickRequest diskUnit1 = MediaPickRequest.ForSlot(machine, disk, 1);
            MediaPickRequest tapeUnit0 = MediaPickRequest.ForSlot(machine, tape, 0);
            MediaPickRequest noMachine = MediaPickRequest.ForSlot(disk, 1);

            Assert.That(diskUnit1.FitCheck, Is.Not.Null);
            Assert.That(diskUnit1.ProblemWith("System-800k.dsk"), Is.EqualTo("That is an 800K disk; this drive reads 400K disks only."));
            Assert.That(diskUnit1.ProblemWith("System-400k.dsk"), Is.Null, "a file the drive reads has no problem");
            Assert.That(tapeUnit0.ProblemWith("Game-800k.cas"), Is.Null, "the tape slot has no such rule");
            Assert.That(noMachine.FitCheck, Is.Null, "without a machine nothing can be asked");
            Assert.That(noMachine.ProblemWith("System-800k.dsk"), Is.Null, "and every file is offered");
        }

        [Test]
        public void Request_ForATypedTarget_FollowsTheChosenKind_LocalAndOnline()
        {
            // A SCSI target takes a disk, a tape or a CD-ROM. The kind chosen on its row decides the folder,
            // the extensions and which online releases fit; with none chosen ("Auto") all three do.
            FakeTypedTargetMachine machine = new FakeTypedTargetMachine();
            StorageSlotDescriptor scsi = machine.GetStorageSlots()[0];
            MediaCatalogueItem disc = TypedItem("iso");
            MediaCatalogueItem disk = TypedItem("hda");

            MediaPickRequest cdrom = MediaPickRequest.ForSlot(machine, scsi, 1, "cdrom");
            Assert.That(cdrom.Categories, Is.EqualTo(new[] { MachineMediaType.OpticalDisks }));
            Assert.That(cdrom.Extensions, Is.EqualTo(new[] { "iso" }));
            Assert.That(cdrom.Description, Does.EndWith("CD-ROM"));
            Assert.That(cdrom.CategoryOf("x.bin"), Is.EqualTo(MachineMediaType.OpticalDisks), "the user chose the kind, not the file's name");
            Assert.That(cdrom.ProblemWith("x.iso"), Is.EqualTo("asked as cdrom"), "the machine is asked about the chosen kind");
            Assert.That(MediaReleaseFilter.KindOf(cdrom, disc, out bool discFits), Is.EqualTo("CD-ROM"));
            Assert.That(discFits, Is.True);
            Assert.That(MediaReleaseFilter.KindOf(cdrom, disk, out bool diskFits), Is.EqualTo("Hard disk"));
            Assert.That(diskFits, Is.False);

            MediaPickRequest auto = MediaPickRequest.ForSlot(machine, scsi, 1, null);
            Assert.That(auto.Categories, Is.EqualTo(new[] { MachineMediaType.HardDisks, MachineMediaType.Tapes, MachineMediaType.OpticalDisks }));
            Assert.That(auto.Extensions, Is.EqualTo(new[] { "hda", "tap", "iso" }));
            Assert.That(auto.DescribeKinds(), Is.EqualTo("hard disk, tape or CD-ROM"));
            Assert.That(auto.CategoryOf("x.iso"), Is.EqualTo(MachineMediaType.OpticalDisks), "the machine says what the file is");
            Assert.That(auto.CategoryOf("x.hda"), Is.EqualTo(MachineMediaType.HardDisks));
            MediaReleaseFilter.KindOf(auto, disc, out discFits);
            MediaReleaseFilter.KindOf(auto, disk, out diskFits);
            Assert.That(discFits && diskFits, Is.True);
        }

        private static MediaCatalogueItem TypedItem(string extension)
        {
            return new MediaCatalogueItem("site", "root", "root/x", "x", string.Empty, 1990, string.Empty, null, new[] { extension }, null, string.Empty);
        }

        // ── Typing releases and checking for updates through the service ────

        [Test]
        public void TypeRelease_ListsTheFolderOnce_AndTheIndexRemembersIt()
        {
            FakeTransport transport = DragonTransport();
            MediaCatalogueService service = new MediaCatalogueService(TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(transport, Path.Combine(_tempRoot, "Cache"))), typeof(FakeStorageMachine), Path.Combine(_tempRoot, "Home"));

            service.BuildIndexes(null);
            MediaCatalogueItem[] backlog = service.UntypedBacklog();
            Assert.That(backlog.Length, Is.EqualTo(4), "the four title folders of Dragon Data Ltd");
            Assert.That(service.IsUpdateCheckDue(), Is.False, "just built");

            MediaCatalogueItem monsters = Find(backlog, "Monsters & Magic");
            int requests = transport.PostedForms.Count;
            MediaCatalogueItem typed = service.TypeRelease(monsters);

            Assert.That(transport.PostedForms.Count, Is.EqualTo(requests + 1), "one listing");
            Assert.That(typed.KnownExtensions, Is.EqualTo(new[] { "cas", "wav" }));
            Assert.That(service.UntypedBacklog().Length, Is.EqualTo(3));
            Assert.That(Find(service.Search(new MediaCatalogueQuery("monsters", 0), null, null), "Monsters & Magic").KnownExtensions, Is.EqualTo(new[] { "cas", "wav" }));

            // The same through the click path: files and the typed item come back together.
            MediaCatalogueRelease release = service.ResolveFilesAndRecordTypes(Find(service.UntypedBacklog(), "Astroblast"));
            Assert.That(release.Item.HasKnownExtensions, Is.True);
            Assert.That(service.UntypedBacklog().Length, Is.EqualTo(2));
        }

        [Test]
        public void CheckForUpdates_NothingChanged_IsOneRequestPerSite()
        {
            FakeTransport transport = DragonTransport();
            MediaCatalogueService service = new MediaCatalogueService(TestShippedSources.WithFakeStorageMachine(MediaCatalogueRegistry.CreateDefault(transport, Path.Combine(_tempRoot, "Cache"))), typeof(FakeStorageMachine), Path.Combine(_tempRoot, "Home"));
            service.BuildIndexes(null);
            int requests = transport.PostedForms.Count;

            Assert.That(service.CheckForUpdates(deep: false, null), Is.EqualTo(0));

            Assert.That(transport.PostedForms.Count, Is.EqualTo(requests + 1));
        }

        private static FakeTransport DragonTransport()
        {
            FakeTransport transport = new FakeTransport();
            string root = "downloads/Software/Dragon";
            transport.OnListing(root, Fixture("wod-dragon-root.json"));
            transport.OnListing(root + "/Dragon Data Ltd", Fixture("wod-dragon-dragon-data-ltd.json"));
            transport.OnListing(root + "/Dragon Data Ltd/Monsters & Magic", Fixture("wod-dragon-monsters-and-magic.json"));
            transport.OnListing(root + "/Dragon Data Ltd/Astroblast", Fixture("wod-dragon-monsters-and-magic.json"));
            transport.OnListing(root + "/Abacus", "{\"files\":{}}");
            transport.OnListing(root + "/Abrasco", "{\"files\":{}}");
            transport.OnListing(root + "/Accord Data", "{\"files\":{}}");
            return transport;
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(SavedPages.Require(name));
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

        // ── MediaPickRequest ─────────────────────────────────────────────────

        [Test]
        public void Request_NormalisesExtensions_AndMatchesAnyCase()
        {
            MediaPickRequest request = new MediaPickRequest(MachineMediaType.Disks, new[] { ".DSK", "vdk", " .Jvc " }, "drive");
            // Downloads: a file it takes, any zip (opened after the download), a gzip of a file it
            // takes; not a gzip of something else, nor a file it does not take.
            Assert.That(request.AcceptsDownload(new MediaCatalogueFile("s", "a/G.dsk", "G.dsk", 1, null, "u")), Is.True);
            Assert.That(request.AcceptsDownload(new MediaCatalogueFile("s", "a/G.zip", "G.zip", 1, null, "u")), Is.True);
            Assert.That(request.AcceptsDownload(new MediaCatalogueFile("s", "a/G.vdk.gz", "G.vdk.gz", 1, null, "u")), Is.True);
            Assert.That(request.AcceptsDownload(new MediaCatalogueFile("s", "a/G.wav.gz", "G.wav.gz", 1, null, "u")), Is.False);
            Assert.That(request.AcceptsDownload(new MediaCatalogueFile("s", "a/G.wav", "G.wav", 1, null, "u")), Is.False);

            Assert.That(request.Extensions, Is.EqualTo(new[] { "dsk", "vdk", "jvc" }));
            Assert.That(request.Accepts(".dsk"), Is.True);
            Assert.That(request.Accepts("VDK"), Is.True);
            Assert.That(request.AcceptsFile(Path.Combine("x", "Game.JVC")), Is.True);
            Assert.That(request.AcceptsFile("Game.cas"), Is.False);
            Assert.That(request.AcceptsFile("Game.dsk.part"), Is.False, "an unfinished download is not offered");
        }

        [Test]
        public void Request_ForSlot_TakesTheSlotsKindAndExtensions()
        {
            StorageSlotDescriptor slot = new StorageSlotDescriptor("disk", MachineMediaType.Disks, 2, "Floppy drive", new[] { ".dsk" }, unitLabels: new[] { "Drive 0", "Drive 1" });

            MediaPickRequest request = MediaPickRequest.ForSlot(slot, 1);

            Assert.That(request.Category, Is.EqualTo(MachineMediaType.Disks));
            Assert.That(request.Extensions, Is.EqualTo(new[] { "dsk" }));
            Assert.That(request.Description, Is.EqualTo("Floppy drive, Drive 1"));
        }

        // ── Keep a file in the machine's media folder ────────────────────────

        [Test]
        public void SaveToMediaFolder_CopiesIntoTheDeclaredFolder_AndLeavesTheDownload()
        {
            MediaCatalogueService service = NewService();
            string download = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.dsk"), 1, 2, 3);

            string saved = service.SaveToMediaFolder(download, MachineMediaType.Disks);

            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeStorageMachine), MachineMediaType.Disks);
            Assert.That(saved, Is.EqualTo(Path.Combine(folder, "Game.dsk")));
            Assert.That(File.ReadAllBytes(saved), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(File.Exists(download), Is.True, "the download stays as the site sent it");
        }

        [Test]
        public void SaveToMediaFolder_SameBytesAlreadySaved_ReturnsThatFile()
        {
            MediaCatalogueService service = NewService();
            string download = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.dsk"), 1, 2, 3);
            string first = service.SaveToMediaFolder(download, MachineMediaType.Disks);

            string second = service.SaveToMediaFolder(download, MachineMediaType.Disks);

            Assert.That(second, Is.EqualTo(first));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(first)!).Length, Is.EqualTo(1));
        }

        [Test]
        public void SaveToMediaFolder_DifferentFileOfThatName_IsNeverOverwritten()
        {
            MediaCatalogueService service = NewService();
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeStorageMachine), MachineMediaType.Disks);
            string usersOwn = WriteFile(Path.Combine(folder, "Game.dsk"), 9);
            WriteFile(Path.Combine(folder, "Game (2).dsk"), 8);
            string download = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.dsk"), 1, 2, 3);

            string saved = service.SaveToMediaFolder(download, MachineMediaType.Disks);

            Assert.That(saved, Is.EqualTo(Path.Combine(folder, "Game (3).dsk")));
            Assert.That(File.ReadAllBytes(usersOwn), Is.EqualTo(new byte[] { 9 }), "the user's file is untouched");
            Assert.That(File.ReadAllBytes(saved), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        [Test]
        public void SaveToMediaFolder_CartridgeGoesToTheCartridgeFolder()
        {
            MediaCatalogueService service = NewService();
            string download = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.rom"), 7);

            string saved = service.SaveToMediaFolder(download, MachineMediaType.Cartridges);

            Assert.That(Path.GetDirectoryName(saved), Is.EqualTo(RetroCorePaths.GetDeclaredMediaPath(typeof(FakeStorageMachine), MachineMediaType.Cartridges)));
        }

        // ── Copy before a writable mount ─────────────────────────────────────

        [Test]
        public void PrepareForMount_CopiesOnlyAWritableDownloadedDisk()
        {
            MediaCatalogueService service = NewService();
            string download = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.dsk"), 1);
            string usersOwn = WriteFile(Path.Combine(_tempRoot, "Mine", "Mine.dsk"), 2);
            string tape = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.cas"), 3);

            string writable = service.PrepareForMount(download, MachineMediaType.Disks, readOnly: false);

            Assert.That(writable, Is.Not.EqualTo(download), "a writable download is copied first");
            Assert.That(File.Exists(writable), Is.True);
            Assert.That(service.PrepareForMount(download, MachineMediaType.Disks, readOnly: true), Is.EqualTo(download), "read-only uses the download");
            Assert.That(service.PrepareForMount(usersOwn, MachineMediaType.Disks, readOnly: false), Is.EqualTo(usersOwn), "the user's own file is theirs to write");
            Assert.That(service.PrepareForMount(tape, MachineMediaType.Tapes, readOnly: false), Is.EqualTo(tape), "only disks are copied");
        }

        // ── What a download offers ───────────────────────────────────────────

        [Test]
        public void MountableCandidates_FileOrZipMembers_ForTheRequest()
        {
            MediaCatalogueService service = NewService();
            MediaPickRequest disks = new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "drive");
            string dsk = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Game.dsk"), 1);
            string zipPath = Path.Combine(service.DownloadsRoot, "site", "Pack.zip");
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                AddEntry(zip, "A.dsk", 1);
                AddEntry(zip, "B.cas", 2);
            }

            Assert.That(service.MountableCandidates(dsk, disks), Is.EqualTo(new[] { dsk }));
            string[] fromZip = service.MountableCandidates(zipPath, disks);
            Assert.That(fromZip.Length, Is.EqualTo(1));
            Assert.That(Path.GetFileName(fromZip[0]), Is.EqualTo("A.dsk"));
            Assert.That(service.MountableCandidates(zipPath, new MediaPickRequest(MachineMediaType.Disks, Array.Empty<string>(), "none")), Is.Empty,
                "a target that names no extension takes nothing, not every member");
        }

        // ── This-computer list and recent list ───────────────────────────────

        [Test]
        public void ListLocalFiles_RecentFirst_ThenMediaFolder_ThenDownloads_EachOnce()
        {
            MediaCatalogueService service = NewService();
            MediaPickRequest disks = new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "drive");
            string folder = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeStorageMachine), MachineMediaType.Disks);
            string inFolder = WriteFile(Path.Combine(folder, "Folder.dsk"), 1);
            string recentElsewhere = WriteFile(Path.Combine(_tempRoot, "Elsewhere", "Recent.dsk"), 2);
            string downloaded = WriteFile(Path.Combine(service.DownloadsRoot, "site", "Down.dsk"), 3);
            WriteFile(Path.Combine(service.DownloadsRoot, "site", "Half.dsk.part"), 4);
            WriteFile(Path.Combine(folder, "Tape.cas"), 5);
            service.RememberMounted(inFolder);
            service.RememberMounted(recentElsewhere);

            LocalMediaFile[] files = service.ListLocalFiles(disks);

            Assert.That(files.Length, Is.EqualTo(3), "the .part and the .cas are not offered, and the recent folder file is listed once");
            Assert.That(files[0].Path, Is.EqualTo(Path.GetFullPath(recentElsewhere)));
            Assert.That(files[0].Place, Is.EqualTo(LocalMediaPlace.Recent));
            Assert.That(files[1].Path, Is.EqualTo(Path.GetFullPath(inFolder)));
            Assert.That(files[1].Place, Is.EqualTo(LocalMediaPlace.Recent));
            Assert.That(files[2].Path, Is.EqualTo(Path.GetFullPath(downloaded)));
            Assert.That(files[2].Place, Is.EqualTo(LocalMediaPlace.Downloads));
        }

        [Test]
        public void RememberMounted_MovesToTheTop_AndKeepsTwenty()
        {
            MediaCatalogueService service = NewService();
            MediaPickRequest disks = new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "drive");
            string[] paths = new string[25];
            for (int i = 0; i < paths.Length; i++)
            {
                paths[i] = WriteFile(Path.Combine(_tempRoot, "Many", "D" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".dsk"), 1);
                service.RememberMounted(paths[i]);
            }
            service.RememberMounted(paths[10]);

            LocalMediaFile[] files = service.ListLocalFiles(disks);

            Assert.That(files.Length, Is.EqualTo(20));
            Assert.That(files[0].Path, Is.EqualTo(Path.GetFullPath(paths[10])), "mounted again, so first");
            Assert.That(files[1].Path, Is.EqualTo(Path.GetFullPath(paths[24])));
        }

        /// <summary>
        /// The recent list is written again at every mount. A program that holds the file for a
        /// moment, as a virus scanner does after a write, only delays the next write.
        /// </summary>
        [Test]
        public void RememberMounted_WaitsForARecentFileHeldForAMoment()
        {
            MediaCatalogueService service = NewService();
            MediaPickRequest disks = new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "drive");
            string first = WriteFile(Path.Combine(_tempRoot, "Held", "First.dsk"), 1);
            string second = WriteFile(Path.Combine(_tempRoot, "Held", "Second.dsk"), 1);
            service.RememberMounted(first);

            FileStream held = new FileStream(service.RecentFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using (System.Threading.Timer letGo = new System.Threading.Timer(_ => held.Dispose(), null, 200, System.Threading.Timeout.Infinite))
            {
                service.RememberMounted(second);
            }

            LocalMediaFile[] files = service.ListLocalFiles(disks);
            Assert.That(files[0].Path, Is.EqualTo(Path.GetFullPath(second)), "written when the file was let go");
            Assert.That(files[1].Path, Is.EqualTo(Path.GetFullPath(first)));
        }

        [Test]
        public void ListLocalFiles_DamagedRecentFile_StartsAgain()
        {
            MediaCatalogueService service = NewService();
            Directory.CreateDirectory(Path.GetDirectoryName(service.RecentFilePath)!);
            File.WriteAllText(service.RecentFilePath, "{ not json");

            LocalMediaFile[] files = service.ListLocalFiles(new MediaPickRequest(MachineMediaType.Disks, new[] { ".dsk" }, "drive"));

            Assert.That(files, Is.Empty);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private MediaCatalogueService NewService()
        {
            return new MediaCatalogueService(_registry, typeof(FakeStorageMachine), Path.Combine(_tempRoot, "Home"));
        }

        private static string WriteFile(string path, params byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static void AddEntry(ZipArchive zip, string name, byte value)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name);
            using Stream s = entry.Open();
            s.WriteByte(value);
        }
    }
}
