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
using System.Threading;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Export and import of one named setup, and of a whole machine as a backup, as one checked file
    /// (<see cref="MachineArchive"/>, house UI guide section 17), and the <c>machine.*</c> commands
    /// for both. Every test works in its own temporary folder; the user's home and disk images are
    /// never touched.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class MachineArchiveTests
    {
        private const string Folder = "PC";
        private const string Model = "pcat486";

        private const string SecondFolder = "C64";
        private const string SecondModel = "c64";

        private static readonly MachineConfigKey Key = new MachineConfigKey(Folder, Model);

        private static readonly MachineConfigKey SecondKey = new MachineConfigKey(SecondFolder, SecondModel);

        private string _temp = string.Empty;
        private string _root = string.Empty;
        private string _machines = string.Empty;
        private string _exports = string.Empty;
        private string _elsewhere = string.Empty;
        // The folders in use before this test gave its own (RetroCorePaths.UseFoldersUntilDisposed).
        private RetroCorePaths.FoldersScope? _savedRoot;

        [SetUp]
        public void SetUp()
        {
            _temp = Path.Combine(Path.GetTempPath(), "MachineArchiveTests-" + Guid.NewGuid().ToString("N"));
            _root = Path.Combine(_temp, "home");
            _machines = Path.Combine(_root, RetroCorePaths.MachinesSubfolder);
            _exports = Path.Combine(_root, "Exports");
            _elsewhere = Path.Combine(_temp, "elsewhere");
            Directory.CreateDirectory(_machines);
            Directory.CreateDirectory(_elsewhere);
        }

        [TearDown]
        public void TearDown()
        {
            _savedRoot?.Dispose();
            _savedRoot = null;
            if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
        }

        // ── One setup ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A setup file holds the setup's own folder and ONLY the disk images and ROM it names (one
        /// from outside the machine folder too); imported into another home it is a working setup
        /// whose images are all on disk, and it can be loaded at once.
        /// </summary>
        [Test]
        public void Setup_RoundTrip_HoldsOnlyWhatItNames_AndIsUsableAtOnce()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);

            MachineArchiveResult exported = archive.ExportSetup(Key, "dos 6.22", Info(), null, false, null, CancellationToken.None);
            Assert.That(exported.Ok, Is.True, exported.Message);
            Assert.That(exported.Name, Is.EqualTo("DOS 6.22"), "found by name without case");
            Assert.That(Path.GetDirectoryName(exported.Path), Is.EqualTo(_exports));
            Assert.That(exported.Path, Does.EndWith(MachineArchive.SetupExtension));

            MachineArchiveManifest manifest = MachineArchive.ReadManifest(exported.Path!, out string? problem)!;
            Assert.That(problem, Is.Null);
            Assert.That(manifest.Kind, Is.EqualTo(MachineArchive.KindSetup));
            Assert.That(manifest.MachineName, Is.EqualTo(Folder));
            Assert.That(manifest.MachineId, Is.EqualTo(Model));
            Assert.That(manifest.SetupName, Is.EqualTo("DOS 6.22"));
            Assert.That(manifest.Description, Is.EqualTo("DOS from floppy"), "the setup's own description");
            List<string> paths = new List<string>();
            for (int i = 0; i < manifest.Files.Length; i++) paths.Add(manifest.Files[i].Path);
            paths.Sort(StringComparer.Ordinal);
            Assert.That(paths, Is.EqualTo(new[] { "media/dos.img", "media/ext.img", "roms/bios.rom", "setup/Nvram/cmos.bin", "setup/setup.json" }),
                "not unused.img, not the other setup's other.img");
            Assert.That(manifest.Media.Length, Is.EqualTo(4), "two drives with the same image, the outside image, the ROM");

            // Into a fresh home on "another computer".
            string otherMachines = Path.Combine(_temp, "other", RetroCorePaths.MachinesSubfolder);
            MachineArchive other = new MachineArchive(otherMachines, _exports, _ => long.MaxValue);
            MachineArchiveResult imported = other.ImportSetup(exported.Path!, null, null, CancellationToken.None);
            Assert.That(imported.Ok, Is.True, imported.Message);
            Assert.That(imported.Name, Is.EqualTo("DOS 6.22"));

            string home = Path.Combine(otherMachines, Folder);
            Assert.That(File.ReadAllBytes(Path.Combine(home, "Media", "dos.img")), Is.EqualTo(Bytes(3000, 13)));
            Assert.That(File.ReadAllBytes(Path.Combine(home, "Media", "ext.img")), Is.EqualTo(Bytes(1500, 5)), "the outside image is brought in, into Media");
            Assert.That(File.ReadAllBytes(Path.Combine(home, "ROMs", "bios.rom")), Is.EqualTo(Bytes(4096, 3)));
            Assert.That(File.Exists(Path.Combine(home, "Media", "unused.img")), Is.False);
            Assert.That(File.ReadAllBytes(Path.Combine(home, "Setups", Model, "DOS 6.22", "Nvram", "cmos.bin")), Is.EqualTo(Bytes(64, 9)));
            Assert.That(Directory.GetDirectories(otherMachines, ".import-*"), Is.Empty, "no hidden folder is left");

            MachineSetupStore store = new MachineSetupStore(Path.GetDirectoryName(otherMachines)!);
            MachineConfig config = store.ReadSetup(Key, "DOS 6.22")!;
            Assert.That(config, Is.Not.Null);
            Assert.That(config.Storage!.Disks![0].Path, Is.EqualTo(Path.Combine(home, "Media", "dos.img")));
            Assert.That(config.Storage.Disks[1].Path, Is.EqualTo(Path.Combine(home, "Media", "dos.img")));
            Assert.That(config.Storage.Disks[2].Path, Is.EqualTo(Path.Combine(home, "Media", "ext.img")), "now inside Media");
            Assert.That(config.Storage.Disks[2].SlotId, Is.EqualTo("ide"), "the rest of the settings kept");
            Assert.That(config.Roms!["bios"], Is.EqualTo("bios.rom"));
            Assert.That(MachineSetupStore.MissingImagesOf(config), Is.Empty);
            Assert.That(store.Load(Key, "DOS 6.22", out string? loadProblem), Is.True, loadProblem);
        }

        /// <summary>
        /// Imported where the setup came from: the name is taken, so it becomes "(2)", then "(3)";
        /// the identical disk images and ROM are used as they are (no copies), and the other setups
        /// are untouched.
        /// </summary>
        [Test]
        public void Setup_NameClash_GetsANumber_ReusesIdenticalMedia_AndLeavesOtherSetupsAlone()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            string home = Path.Combine(_machines, Folder);
            string dosSettings = Path.Combine(home, "Setups", Model, "DOS 6.22", "setup.json");
            string otherSettings = Path.Combine(home, "Setups", Model, "Other", "setup.json");
            byte[] dosBefore = File.ReadAllBytes(dosSettings);
            byte[] otherBefore = File.ReadAllBytes(otherSettings);
            int mediaBefore = Directory.GetFiles(Path.Combine(home, "Media")).Length;

            // The outside image is NOT in Media here, so that one is brought in once; the rest are reused.
            MachineArchiveResult first = archive.ImportSetup(file, null, null, CancellationToken.None);
            Assert.That(first.Ok, Is.True, first.Message);
            Assert.That(first.Name, Is.EqualTo("DOS 6.22 (2)"));
            Assert.That(first.Message, Does.Contain("is named 'DOS 6.22 (2)'").And.Contain("used as they are"));
            Assert.That(Directory.GetFiles(Path.Combine(home, "Media")).Length, Is.EqualTo(mediaBefore + 1), "only ext.img is new");
            Assert.That(Directory.GetFiles(Path.Combine(home, "ROMs")).Length, Is.EqualTo(1), "the same ROM is used, not copied");

            MachineArchiveResult second = archive.ImportSetup(file, null, null, CancellationToken.None);
            Assert.That(second.Name, Is.EqualTo("DOS 6.22 (3)"), second.Message);
            Assert.That(Directory.GetFiles(Path.Combine(home, "Media")).Length, Is.EqualTo(mediaBefore + 1), "ext.img is now there too, the same bytes");

            Assert.That(File.ReadAllBytes(dosSettings), Is.EqualTo(dosBefore), "the original setup is untouched");
            Assert.That(File.ReadAllBytes(otherSettings), Is.EqualTo(otherBefore), "and so is the other one");
            MachineSetupStore store = new MachineSetupStore(_root);
            Assert.That(store.GetCurrentName(Key), Is.EqualTo("DOS 6.22"), "the setup in use is not changed");
            List<MachineSetupInfo> setups = store.List(Key);
            Assert.That(setups.Count, Is.EqualTo(4));
            MachineConfig two = store.ReadSetup(Key, "DOS 6.22 (2)")!;
            Assert.That(two.Name, Is.EqualTo("DOS 6.22 (2)"));
            Assert.That(two.Storage!.Disks![0].Path, Is.EqualTo(Path.Combine(home, "Media", "dos.img")), "points at the image that was there");
        }

        /// <summary>
        /// A different disk image of the same name is there: it is never overwritten; the imported
        /// one gets a new name and the new setup points to it.
        /// </summary>
        [Test]
        public void Setup_DifferentMediaOfTheSameName_GetsANewName_AndNothingIsOverwritten()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            string media = Path.Combine(_machines, Folder, "Media");
            byte[] changed = Bytes(3000, 77);
            File.WriteAllBytes(Path.Combine(media, "dos.img"), changed);

            MachineArchiveResult imported = archive.ImportSetup(file, null, null, CancellationToken.None);
            Assert.That(imported.Ok, Is.True, imported.Message);
            Assert.That(imported.Message, Does.Contain("got a new name"));
            Assert.That(File.ReadAllBytes(Path.Combine(media, "dos.img")), Is.EqualTo(changed), "the image that was there is untouched");
            Assert.That(File.ReadAllBytes(Path.Combine(media, "dos (2).img")), Is.EqualTo(Bytes(3000, 13)), "the imported one, under a new name");

            MachineConfig config = new MachineSetupStore(_root).ReadSetup(Key, imported.Name!)!;
            Assert.That(config.Storage!.Disks![0].Path, Is.EqualTo(Path.Combine(media, "dos (2).img")));
            Assert.That(config.Storage.Disks[1].Path, Is.EqualTo(Path.Combine(media, "dos (2).img")), "both drives that shared it");
        }

        /// <summary>A setup file with one damaged image is refused and leaves no setup, no image and no hidden folder.</summary>
        [Test]
        public void Setup_DamagedFile_IsRefused_AndLeavesNothing()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            string bad = Path.Combine(_temp, "bad" + MachineArchive.SetupExtension);
            File.Copy(file, bad);
            using (ZipArchive zip = ZipFile.Open(bad, ZipArchiveMode.Update))
            {
                zip.GetEntry("roms/bios.rom")!.Delete();
                using Stream s = zip.CreateEntry("roms/bios.rom").Open();
                byte[] rom = Bytes(4096, 3);
                rom[10] ^= 0xFF;
                s.Write(rom, 0, rom.Length);
            }
            string other = Path.Combine(_temp, "other", RetroCorePaths.MachinesSubfolder);
            MachineArchive into = new MachineArchive(other, _exports, _ => long.MaxValue);

            MachineArchiveResult result = into.ImportSetup(bad, null, null, CancellationToken.None);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Message, Does.Contain("damaged").And.Contain("roms/bios.rom").And.Contain("Nothing was imported"));
            Assert.That(Directory.GetFileSystemEntries(other), Is.Empty, "no machine folder, no image and no hidden folder");
        }

        /// <summary>A setup that names an image that is not on disk is not exported; a setup that is not there is named.</summary>
        [Test]
        public void Setup_Export_RefusesAMissingImage_AndAnUnknownSetup()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            File.Delete(Path.Combine(_elsewhere, "ext.img"));
            MachineArchiveResult missing = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None);
            Assert.That(missing.Ok, Is.False);
            Assert.That(missing.Message, Does.Contain("ext.img").And.Contain("not on disk").And.Contain("No file was written"));

            MachineArchiveResult unknown = archive.ExportSetup(Key, "Windows", Info(), null, false, null, CancellationToken.None);
            Assert.That(unknown.Message, Does.Contain("no setup called 'Windows'").And.Contain("'Other'"));
            Assert.That(Directory.Exists(_exports) ? Directory.GetFiles(_exports) : Array.Empty<string>(), Is.Empty);
        }

        /// <summary>A setup file is not a backup and a backup is not a setup file: each import says which to use.</summary>
        [Test]
        public void Kinds_AreNotMixedUp()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string setupFile = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            string machineFile = archive.Export(Folder, Info(), null, false, null, CancellationToken.None).Path!;
            Assert.That(MachineArchive.ReadManifest(machineFile, out _)!.Kind, Is.EqualTo(MachineArchive.KindMachine));

            Assert.That(archive.Import(setupFile, true, null, CancellationToken.None).Message, Does.Contain("holds one setup").And.Contain("Import setup"));
            Assert.That(archive.ImportSetup(machineFile, null, null, CancellationToken.None).Message, Does.Contain("backup of a whole machine"));
        }

        // ── Whole-machine backup ──────────────────────────────────────────────────────────────

        /// <summary>A backup restored where its folder is free gives the same files byte for byte, empty folders too.</summary>
        [Test]
        public void Backup_RoundTrip_GivesTheSameFilesByteForByte()
        {
            string source = MakeMachine("Macintosh");
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            List<long> seen = new List<long>();

            MachineArchiveResult exported = archive.Export("Macintosh", Info(), null, false, (done, _, _) => seen.Add(done), CancellationToken.None);
            Assert.That(exported.Ok, Is.True, exported.Message);
            Assert.That(Path.GetDirectoryName(exported.Path), Is.EqualTo(_exports), "the Exports folder by default");
            Assert.That(exported.Path, Does.EndWith(MachineArchive.Extension));
            Assert.That(seen.Count, Is.GreaterThan(0), "progress was told");

            MachineArchiveManifest? manifest = MachineArchive.ReadManifest(exported.Path!, out string? problem);
            Assert.That(problem, Is.Null);
            Assert.That(manifest!.MachineName, Is.EqualTo("Macintosh"));
            Assert.That(manifest.MachineTypes, Is.EqualTo(new[] { "macplus", "maciici" }));
            Assert.That(manifest.Description, Is.EqualTo("A test Mac"));
            Assert.That(manifest.AppVersion, Is.EqualTo("9.9.9"));
            Assert.That(manifest.Files.Length, Is.EqualTo(3));
            Assert.That(manifest.Folders, Is.EqualTo(new[] { "Media/Empty" }));

            string keep = Path.Combine(_temp, "kept");
            Directory.Move(source, keep);
            MachineArchiveResult imported = archive.Import(exported.Path!, false, null, CancellationToken.None);
            Assert.That(imported.Ok, Is.True, imported.Message);
            Assert.That(imported.Name, Is.EqualTo("Macintosh"));
            AssertSameFiles(keep, source);
            Assert.That(Directory.Exists(Path.Combine(source, "Media", "Empty")), Is.True, "empty folders come back too");
            Assert.That(Directory.GetDirectories(_machines, ".import-*"), Is.Empty, "no hidden folder is left");
        }

        /// <summary>
        /// The machine folder is there: without "replace" nothing at all happens (no "(2)" folder);
        /// with it the backup takes its place and the old folder is kept as a copy beside it.
        /// </summary>
        [Test]
        public void Backup_FolderThere_NeedsReplace_AndReplaceKeepsTheOldFolder()
        {
            string source = MakeMachine("C64");
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = archive.Export("C64", Info(), null, false, null, CancellationToken.None).Path!;
            string keep = Path.Combine(_temp, "as exported");
            CopyFolder(source, keep);
            File.WriteAllText(Path.Combine(source, "changed since.txt"), "newer");

            MachineArchiveResult asked = archive.Import(file, false, null, CancellationToken.None);
            Assert.That(asked.Ok, Is.False);
            Assert.That(asked.NeedsReplace, Is.True);
            Assert.That(asked.Message, Does.Contain("Replace").And.Contain("Cancel").And.Contain("Nothing was imported"));
            Assert.That(Directory.GetDirectories(_machines), Is.EqualTo(new[] { source }), "no (2) folder, nothing else");
            Assert.That(File.Exists(Path.Combine(source, "changed since.txt")), Is.True);

            MachineArchiveResult replaced = archive.Import(file, true, null, CancellationToken.None);
            Assert.That(replaced.Ok, Is.True, replaced.Message);
            AssertSameFiles(keep, source);
            string[] folders = Directory.GetDirectories(_machines);
            Assert.That(folders.Length, Is.EqualTo(2));
            string old = folders[0] == source ? folders[1] : folders[0];
            Assert.That(Path.GetFileName(old), Does.StartWith("C64 (old copy "));
            Assert.That(replaced.Message, Does.Contain(old));
            Assert.That(File.ReadAllText(Path.Combine(old, "changed since.txt")), Is.EqualTo("newer"), "the old folder is kept whole");
        }

        [Test]
        public void Export_RefusesToOverwriteANamedFile_UnlessTheUserAgreed()
        {
            MakeMachine("C64");
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string target = Path.Combine(_temp, "backup" + MachineArchive.Extension);
            File.WriteAllText(target, "someone's file");

            MachineArchiveResult refused = archive.Export("C64", Info(), target, false, null, CancellationToken.None);
            Assert.That(refused.Ok, Is.False);
            Assert.That(refused.Message, Does.Contain("not overwritten"));
            Assert.That(File.ReadAllText(target), Is.EqualTo("someone's file"));

            MachineArchiveResult replaced = archive.Export("C64", Info(), target, true, null, CancellationToken.None);
            Assert.That(replaced.Ok, Is.True, replaced.Message);
            Assert.That(MachineArchive.ReadManifest(target, out _), Is.Not.Null);

            // Two default exports in the same minute get two files.
            string first = archive.Export("C64", Info(), null, false, null, CancellationToken.None).Path!;
            string second = archive.Export("C64", Info(), null, false, null, CancellationToken.None).Path!;
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(File.Exists(first) && File.Exists(second), Is.True);
        }

        [Test]
        public void DamagedFile_IsRefused_AndLeavesNothing()
        {
            MakeMachine("C64");
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = archive.Export("C64", Info(), null, false, null, CancellationToken.None).Path!;
            Directory.Delete(Path.Combine(_machines, "C64"), true);

            // One file's bytes changed inside the zip; the list still has the old check sum.
            string bad = Path.Combine(_temp, "bad" + MachineArchive.Extension);
            File.Copy(file, bad);
            using (ZipArchive zip = ZipFile.Open(bad, ZipArchiveMode.Update))
            {
                zip.GetEntry(MachineArchive.FilesFolder + "ROMs/kernal.bin")!.Delete();
                ZipArchiveEntry entry = zip.CreateEntry(MachineArchive.FilesFolder + "ROMs/kernal.bin");
                using Stream s = entry.Open();
                byte[] changed = Bytes(8192, 7);
                changed[100] ^= 0xFF;
                s.Write(changed, 0, changed.Length);
            }

            MachineArchiveResult result = archive.Import(bad, false, null, CancellationToken.None);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Message, Does.Contain("damaged").And.Contain("ROMs/kernal.bin").And.Contain("Nothing was imported"));
            Assert.That(Directory.GetFileSystemEntries(_machines), Is.Empty, "no machine and no hidden folder left");
        }

        [Test]
        public void WrongFiles_AreRefusedInPlainWords()
        {
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);

            string text = Path.Combine(_temp, "notes" + MachineArchive.Extension);
            File.WriteAllText(text, "just text");
            MachineArchiveResult notZip = archive.Import(text, false, null, CancellationToken.None);
            Assert.That(notZip.Ok, Is.False);
            Assert.That(notZip.Message, Does.Contain("is not a RetroCore machine or setup file"));

            string plainZip = Path.Combine(_temp, "other.zip");
            using (ZipArchive zip = ZipFile.Open(plainZip, ZipArchiveMode.Create)) zip.CreateEntry("readme.txt");
            MachineArchiveResult noManifest = archive.ImportSetup(plainZip, null, null, CancellationToken.None);
            Assert.That(noManifest.Message, Does.Contain("has no " + MachineArchive.ManifestName));

            // A list that points outside the machine folder.
            string escape = Path.Combine(_temp, "escape" + MachineArchive.Extension);
            using (ZipArchive zip = ZipFile.Open(escape, ZipArchiveMode.Create))
            {
                zip.CreateEntry(MachineArchive.FilesFolder + "../../evil.txt");
                using Stream s = zip.CreateEntry(MachineArchive.ManifestName).Open();
                byte[] json = Encoding.UTF8.GetBytes("{\"Format\":1,\"Kind\":\"machine\",\"MachineName\":\"X\",\"Folders\":[],\"Files\":[{\"Path\":\"../../evil.txt\",\"Size\":0,\"Sha256\":\"00\"}]}");
                s.Write(json, 0, json.Length);
            }
            MachineArchiveResult outside = archive.Import(escape, false, null, CancellationToken.None);
            Assert.That(outside.Ok, Is.False);
            Assert.That(outside.Message, Does.Contain("cannot be put inside a machine folder"));
            Assert.That(File.Exists(Path.Combine(_temp, "evil.txt")), Is.False);

            Assert.That(archive.Import(Path.Combine(_temp, "nosuch" + MachineArchive.Extension), false, null, CancellationToken.None).Message, Does.Contain("There is no file"));
            Assert.That(Directory.GetFileSystemEntries(_machines), Is.Empty);
        }

        [Test]
        public void NotEnoughSpace_IsRefusedBeforeAnythingIsWritten()
        {
            MakeMachine("C64");
            MakeSetups(_machines);
            MachineArchive exporter = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = exporter.Export("C64", Info(), null, false, null, CancellationToken.None).Path!;
            string setupFile = exporter.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            Directory.Delete(_machines, true);

            // The machine is 8192 + 3000 + 5 bytes; 1000 are free.
            MachineArchive small = new MachineArchive(_machines, _exports, _ => 1000);
            MachineArchiveResult result = small.Import(file, false, null, CancellationToken.None);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Message, Does.Contain("Not enough free space").And.Contain("Nothing was imported"));
            MachineArchiveResult setup = small.ImportSetup(setupFile, null, null, CancellationToken.None);
            Assert.That(setup.Message, Does.Contain("Not enough free space").And.Contain("Nothing was imported"));
            Assert.That(Directory.GetFileSystemEntries(_machines), Is.Empty);
        }

        [Test]
        public void Export_NotEnoughSpace_IsRefusedBeforeAnythingIsWritten()
        {
            MakeMachine("C64");
            MachineArchive small = new MachineArchive(_machines, _exports, _ => 1000);
            MachineArchiveResult result = small.Export("C64", Info(), null, false, null, CancellationToken.None);
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Message, Does.Contain("Not enough free space to export C64").And.Contain("No file was written"));
            Assert.That(result.Message, Does.Contain(RetroCoreHome.DescribeSize(8192 + 3000 + 5)).And.Contain(RetroCoreHome.DescribeSize(1000)), "both sizes");
            Assert.That(Directory.Exists(_exports) ? Directory.GetFiles(_exports) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void Cancel_LeavesNoFileAndNoFolder()
        {
            MakeMachine("C64");
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            using CancellationTokenSource stop = new CancellationTokenSource();
            stop.Cancel();
            MachineArchiveResult export = archive.Export("C64", Info(), null, false, null, stop.Token);
            Assert.That(export.Ok, Is.False);
            Assert.That(export.Cancelled, Is.True);
            Assert.That(Directory.Exists(_exports) ? Directory.GetFiles(_exports) : Array.Empty<string>(), Is.Empty, "no half file");

            string file = archive.Export("C64", Info(), null, false, null, CancellationToken.None).Path!;
            Directory.Delete(Path.Combine(_machines, "C64"), true);
            MachineArchiveResult import = archive.Import(file, false, null, stop.Token);
            Assert.That(import.Cancelled, Is.True);
            string setupFile = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            Assert.That(archive.ImportSetup(setupFile, null, null, stop.Token).Cancelled, Is.True);
            Assert.That(Directory.GetDirectories(_machines), Is.EqualTo(new[] { Path.Combine(_machines, Folder) }));
            Assert.That(new MachineSetupStore(_root).List(Key).Count, Is.EqualTo(2), "no setup was added");
        }

        // ── All machines, name taken, several files (Ronny, 2026-12-04) ───────────────────

        /// <summary>
        /// Export of all machines writes ONE file per setup per machine (not one large file) into a
        /// new dated folder in Exports, each a normal setup file of its own.
        /// </summary>
        [Test]
        public void ExportAll_WritesOneFilePerSetup_InADatedFolder()
        {
            MakeSetups(_machines);
            MakeSecondType();
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            List<long> seen = new List<long>();

            MachineArchiveResult result = archive.ExportAll(
                new[] { Key, SecondKey, new MachineConfigKey("NoSuch", "nosuch") },
                _ => Info(), (done, total, _) => seen.Add(done), CancellationToken.None);

            Assert.That(result.Ok, Is.True, result.Message);
            Assert.That(Path.GetDirectoryName(result.Path), Is.EqualTo(_exports));
            Assert.That(Path.GetFileName(result.Path), Does.StartWith(MachineArchive.AllMachinesFolderPrefix + DateTime.Now.ToString("yyyy-MM-dd")));
            string[] files = Directory.GetFiles(result.Path!);
            Array.Sort(files, StringComparer.Ordinal);
            string[] names = new string[files.Length];
            for (int i = 0; i < files.Length; i++) names[i] = Path.GetFileName(files[i]);
            Assert.That(names, Is.EqualTo(new[]
            {
                SecondModel + " - Default" + MachineArchive.SetupExtension,
                Model + " - DOS 6.22" + MachineArchive.SetupExtension,
                Model + " - Other" + MachineArchive.SetupExtension,
            }), "one file per setup per machine");
            MachineArchiveManifest other = MachineArchive.ReadManifest(Path.Combine(result.Path!, Model + " - Other" + MachineArchive.SetupExtension), out _)!;
            Assert.That(other.Kind, Is.EqualTo(MachineArchive.KindSetup));
            Assert.That(other.SetupName, Is.EqualTo("Other"));
            Assert.That(other.Files.Length, Is.EqualTo(2), "its settings and other.img only");
            long all = 0;
            for (int i = 0; i < files.Length; i++)
            {
                MachineArchiveManifest m = MachineArchive.ReadManifest(files[i], out _)!;
                for (int k = 0; k < m.Files.Length; k++) all += m.Files[k].Size;
            }
            Assert.That(seen[seen.Count - 1], Is.EqualTo(all), "progress runs over the whole set");
            Assert.That(result.Message, Does.Contain("3 setups"));
        }

        /// <summary>Too little space for the whole set: refused before the first file; cancel removes the whole folder.</summary>
        [Test]
        public void ExportAll_NotEnoughSpace_OrCancel_LeavesNothing()
        {
            MakeSetups(_machines);
            MakeSecondType();

            // Each setup alone fits in 5000 bytes; the set does not.
            MachineArchive small = new MachineArchive(_machines, _exports, _ => 5000);
            MachineArchiveResult refused = small.ExportAll(new[] { Key, SecondKey }, _ => Info(), null, CancellationToken.None);
            Assert.That(refused.Ok, Is.False);
            Assert.That(refused.Message, Does.Contain("Not enough free space to export all machines").And.Contain("No file was written"));
            Assert.That(Directory.GetFileSystemEntries(_exports), Is.Empty);

            // Cancelled while the second file is written: no folder, no file.
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            using CancellationTokenSource stop = new CancellationTokenSource();
            MachineArchiveResult cancelled = archive.ExportAll(new[] { Key, SecondKey }, _ => Info(), (done, _, _) =>
            {
                if (done > 2000) stop.Cancel();
            }, stop.Token);
            Assert.That(cancelled.Cancelled, Is.True, cancelled.Message);
            Assert.That(Directory.GetFileSystemEntries(_exports), Is.Empty, "the dated folder and every file in it are gone");
        }

        /// <summary>
        /// A setup whose name is taken: Ask stops before anything changes; Replace gives the imported
        /// setup the name and keeps the old one as a dated copy, byte for byte.
        /// </summary>
        [Test]
        public void Setup_NameTaken_AskStops_ReplaceKeepsTheOldOneAsADatedCopy()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string file = archive.ExportSetup(Key, "Other", Info(), null, false, null, CancellationToken.None).Path!;
            string otherSettings = Path.Combine(_machines, Folder, "Setups", Model, "Other", "setup.json");
            File.WriteAllText(otherSettings, "{\"Name\":\"Other\",\"Model\":\"" + Model + "\",\"Description\":\"changed after the export\"}");
            byte[] before = File.ReadAllBytes(otherSettings);

            MachineArchiveResult asked = archive.ImportSetup(file, null, MachineArchiveNameChoice.Ask, null, CancellationToken.None);
            Assert.That(asked.Ok, Is.False);
            Assert.That(asked.NeedsReplace, Is.True);
            Assert.That(asked.Message, Does.Contain("Replace").And.Contain("New name").And.Contain("'Other (2)'").And.Contain("Cancel"));
            Assert.That(new MachineSetupStore(_root).List(Key).Count, Is.EqualTo(2), "nothing added");

            MachineArchiveResult replaced = archive.ImportSetup(file, null, MachineArchiveNameChoice.Replace, null, CancellationToken.None);
            Assert.That(replaced.Ok, Is.True, replaced.Message);
            Assert.That(replaced.Name, Is.EqualTo("Other"));
            MachineSetupStore store = new MachineSetupStore(_root);
            List<MachineSetupInfo> setups = store.List(Key);
            Assert.That(setups.Count, Is.EqualTo(3));
            string? copyName = null;
            for (int i = 0; i < setups.Count; i++)
            {
                if (setups[i].Name.StartsWith("Other (old copy " + DateTime.Now.ToString("yyyy-MM-dd"), StringComparison.Ordinal)) copyName = setups[i].Name;
            }
            Assert.That(copyName, Is.Not.Null, "the old one is kept as a dated copy");
            Assert.That(store.ReadSetup(Key, copyName!)!.Description, Is.EqualTo("changed after the export"));
            Assert.That(store.ReadSetup(Key, "Other")!.Description, Is.Null.Or.Empty, "the imported one has the name");
            Assert.That(replaced.Message, Does.Contain("kept as '" + copyName + "'"));
            Assert.That(before.Length, Is.GreaterThan(0));
        }

        /// <summary>
        /// A whole-machine backup whose machine is there, with "new name": every setup in it comes in
        /// as a new setup of that machine, usable, and what was there is untouched.
        /// </summary>
        [Test]
        public void Backup_NewName_BringsItsSetupsInAsNewSetups()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string backup = archive.Export(Folder, Info(), null, false, null, CancellationToken.None).Path!;
            string dosSettings = Path.Combine(_machines, Folder, "Setups", Model, "DOS 6.22", "setup.json");
            byte[] before = File.ReadAllBytes(dosSettings);

            MachineArchiveResult result = archive.Import(backup, MachineArchiveNameChoice.NewName, null, CancellationToken.None);
            Assert.That(result.Ok, Is.True, result.Message);
            MachineSetupStore store = new MachineSetupStore(_root);
            List<MachineSetupInfo> setups = store.List(Key);
            Assert.That(setups.Count, Is.EqualTo(4), result.Message);
            MachineConfig two = store.ReadSetup(Key, "DOS 6.22 (2)")!;
            Assert.That(two, Is.Not.Null);
            Assert.That(MachineSetupStore.MissingImagesOf(two), Is.Empty, "usable: every image it names is on disk");
            Assert.That(store.ReadSetup(Key, "Other (2)"), Is.Not.Null);
            Assert.That(File.ReadAllBytes(dosSettings), Is.EqualTo(before), "the setup that was there is untouched");
            Assert.That(Directory.GetDirectories(_machines, Folder + " (old copy *"), Is.Empty, "the machine folder was not replaced");
            Assert.That(Directory.GetDirectories(_machines, ".import-*"), Is.Empty, "no hidden folder is left");
        }

        /// <summary>
        /// Several files at once: one with "New name", one with "Overwrite" (the old one kept as a dated
        /// copy), one not checked; each does what its row says.
        /// </summary>
        [Test]
        public void ImportMany_MixedNewNameAndOverwrite_EachRowDoesWhatItSays()
        {
            MakeSetups(_machines);
            MakeSecondType();
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string folder = archive.ExportAll(new[] { Key, SecondKey }, _ => Info(), null, CancellationToken.None).Path!;
            string[] files = Directory.GetFiles(folder);
            Array.Sort(files, StringComparer.Ordinal);

            List<MachineArchiveImportItem> items = archive.Inspect(files, null);
            Assert.That(items.Count, Is.EqualTo(3));
            for (int i = 0; i < items.Count; i++)
            {
                Assert.That(items[i].NameTaken, Is.True, items[i].Label);
                Assert.That(items[i].Include, Is.True, "checked by default");
                Assert.That(items[i].Choice, Is.EqualTo(MachineArchiveNameChoice.NewName), "New name by default");
            }
            Assert.That(items[1].Label, Is.EqualTo(Model + " - DOS 6.22"));
            Assert.That(items[1].Size, Is.EqualTo(3000 + 1500 + 4096 + 64 + new FileInfo(Path.Combine(_machines, Folder, "Setups", Model, "DOS 6.22", "setup.json")).Length));
            items[0].Include = false;
            items[2].Choice = MachineArchiveNameChoice.Replace;

            MachineArchiveBatchResult result = archive.ImportMany(items, null, CancellationToken.None);
            Assert.That(result.Ok, Is.True, result.Message);
            Assert.That(result.Imported, Is.EqualTo(2));
            MachineSetupStore store = new MachineSetupStore(_root);
            Assert.That(store.ReadSetup(Key, "DOS 6.22 (2)"), Is.Not.Null, "new name");
            Assert.That(store.List(Key).Count, Is.EqualTo(4), "DOS 6.22, its (2), Other, and Other's old copy");
            Assert.That(CopyOf(store, Key, "Other"), Is.Not.Null, "overwrite keeps the old one as a dated copy");
            Assert.That(store.List(SecondKey).Count, Is.EqualTo(1), "the row that was not checked did nothing");
        }

        /// <summary>
        /// Cancel during a list import, after one item is fully in (one that overwrote a setup): every
        /// item is taken back, the old setup has its name again, nothing new is left.
        /// </summary>
        [Test]
        public void ImportMany_Cancel_TakesBackEverything()
        {
            MakeSetups(_machines);
            MachineArchive archive = new MachineArchive(_machines, _exports, _ => long.MaxValue);
            string other = archive.ExportSetup(Key, "Other", Info(), null, false, null, CancellationToken.None).Path!;
            string dos = archive.ExportSetup(Key, "DOS 6.22", Info(), null, false, null, CancellationToken.None).Path!;
            string otherSettings = Path.Combine(_machines, Folder, "Setups", Model, "Other", "setup.json");
            File.WriteAllText(otherSettings, "{\"Name\":\"Other\",\"Model\":\"" + Model + "\",\"Description\":\"the one that was there\",\"Storage\":{\"Disks\":[{\"SlotId\":\"fdc\",\"Unit\":0,\"Path\":\"other.img\"}]}}");
            byte[] otherBefore = File.ReadAllBytes(otherSettings);
            string[] mediaBefore = Directory.GetFiles(Path.Combine(_machines, Folder, "Media"));

            List<MachineArchiveImportItem> items = archive.Inspect(new[] { other, dos }, null);
            items[0].Choice = MachineArchiveNameChoice.Replace;
            using CancellationTokenSource stop = new CancellationTokenSource();
            long firstSize = items[0].Size;
            MachineArchiveBatchResult result = archive.ImportMany(items, (done, _, _) =>
            {
                // Well into the second file: the first is completely in by now.
                if (done > firstSize + 100) stop.Cancel();
            }, stop.Token);

            Assert.That(result.Cancelled, Is.True, result.Message);
            Assert.That(result.Message, Does.Contain("nothing was imported"));
            MachineSetupStore store = new MachineSetupStore(_root);
            List<MachineSetupInfo> setups = store.List(Key);
            Assert.That(setups.Count, Is.EqualTo(2), "no setup added, no old copy left");
            MachineConfig back = store.ReadSetup(Key, "Other")!;
            Assert.That(back, Is.Not.Null, "the overwritten setup has its name back");
            Assert.That(back.Description, Is.EqualTo("the one that was there"), "and it is the old one, not the imported one");
            Assert.That(otherBefore.Length, Is.GreaterThan(0));
            Assert.That(Directory.GetFiles(Path.Combine(_machines, Folder, "Media")), Is.EqualTo(mediaBefore), "no disk image left behind (ext.img came in and went again)");
            Assert.That(Directory.GetDirectories(_machines, ".import-*"), Is.Empty);
        }


        /// <summary>
        /// The four commands in their own home: a setup name in quotes, a file name with a space in
        /// quotes from the Exports folder, and a backup restore that needs the word replace.
        /// </summary>
        [Test]
        public void Commands_ExportAndImport_SetupsAndBackups_InTheirOwnHome()
        {
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_root, _root);
            MakeSetups(_machines);
            Sink sink = new Sink();
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new HostCommandRunnerTests.TestPrompter(),
                Session = new MachineSession(factory: _ => new object()),
                Catalogue = new OneMachineCatalogue(),
            });
            Assert.That(boot.Registry.FindCommand(MachineArchiveCommandModule.ExportSetupCommand), Is.Not.Null);
            Assert.That(boot.Registry.FindCommand(MachineArchiveCommandModule.ImportSetupCommand), Is.Not.Null);
            Assert.That(boot.Registry.FindCommand(MachineArchiveCommandModule.ExportCommand), Is.Not.Null);
            Assert.That(boot.Registry.FindCommand(MachineArchiveCommandModule.ImportCommand), Is.Not.Null);

            boot.Dispatcher.InvokeText("machine.export-setup " + Model + " \"DOS 6.22\"", boot.Context);
            Assert.That(sink.Errors, Is.Empty, string.Join("\n", sink.Errors));
            string[] made = Directory.GetFiles(RetroCorePaths.GetExportsRoot());
            Assert.That(made, Has.Length.EqualTo(1));
            Assert.That(sink.Lines.Exists(l => l.StartsWith("machine.export-setup: 100%", StringComparison.Ordinal)), Is.True, string.Join("\n", sink.Lines));

            string spaced = Path.Combine(RetroCorePaths.GetExportsRoot(), "my dos" + MachineArchive.SetupExtension);
            File.Move(made[0], spaced);
            boot.Dispatcher.InvokeText("machine.import-setup \"my dos" + MachineArchive.SetupExtension + "\"", boot.Context);
            Assert.That(sink.Errors, Is.Empty, string.Join("\n", sink.Errors));
            Assert.That(new MachineSetupStore(_root).ReadSetup(Key, "DOS 6.22 (2)"), Is.Not.Null);

            boot.Dispatcher.InvokeText("machine.export-setup nosuchtype Default", boot.Context);
            Assert.That(sink.Errors.Count, Is.EqualTo(1));
            Assert.That(sink.Errors[0], Does.Contain("no machine type 'nosuchtype'"));

            // Whole-machine backup: refused without replace, done with it.
            string backup = Path.Combine(_temp, "pc" + MachineArchive.Extension);
            boot.Dispatcher.InvokeText("machine.export " + Model + " " + backup, boot.Context);
            Assert.That(sink.Errors.Count, Is.EqualTo(1), string.Join("\n", sink.Errors));
            boot.Dispatcher.InvokeText("machine.import " + backup, boot.Context);
            Assert.That(sink.Errors.Count, Is.EqualTo(2));
            Assert.That(sink.Errors[1], Does.Contain("is there already").And.Contain("machine.import replace "));
            boot.Dispatcher.InvokeText("machine.import replace " + backup, boot.Context);
            Assert.That(sink.Errors.Count, Is.EqualTo(2), string.Join("\n", sink.Errors));
            Assert.That(Directory.GetDirectories(_machines, Folder + " (old copy *"), Has.Length.EqualTo(1), string.Join("\n", sink.Lines) + "\n" + string.Join("\n", Directory.GetFileSystemEntries(_machines)));

            boot.Dispatcher.InvokeText("machine.export " + Model + " " + backup, boot.Context);
            Assert.That(sink.Errors.Count, Is.EqualTo(3), "an existing file is never overwritten by the command");
        }

        /// <summary>
        /// 'machine.export-setup all' writes one file per setup into a dated folder; 'machine.import-setup
        /// &lt;folder&gt; overwrite skip Other' lists every file, overwrites the taken one (keeping a dated
        /// copy) and leaves out the skipped one; 'machine.import new-name' brings a backup's setups in.
        /// </summary>
        [Test]
        public void Commands_ExportAll_ImportFolder_OverwriteAndSkip()
        {
            _savedRoot = RetroCorePaths.UseFoldersUntilDisposed(_root, _root);
            MakeSetups(_machines);
            Sink sink = new Sink();
            CliBootstrapResult boot = CliIntegrationBootstrap.Create(new CliBootstrapOptions
            {
                OutputSink = sink,
                Prompter = new HostCommandRunnerTests.TestPrompter(),
                Session = new MachineSession(factory: _ => new object()),
                Catalogue = new OneMachineCatalogue(),
            });

            boot.Dispatcher.InvokeText("machine.export-setup all", boot.Context);
            Assert.That(sink.Errors, Is.Empty, string.Join("\n", sink.Errors));
            string[] folders = Directory.GetDirectories(RetroCorePaths.GetExportsRoot());
            Assert.That(folders, Has.Length.EqualTo(1));
            Assert.That(Path.GetFileName(folders[0]), Does.StartWith(MachineArchive.AllMachinesFolderPrefix));
            Assert.That(Directory.GetFiles(folders[0]), Has.Length.EqualTo(2), "one file per setup");

            boot.Dispatcher.InvokeText("machine.import-setup \"" + folders[0] + "\" overwrite skip Other", boot.Context);
            Assert.That(sink.Errors, Is.Empty, string.Join("\n", sink.Errors) + "\n" + string.Join("\n", sink.Lines));
            Assert.That(sink.Lines.Exists(l => l.Contains(Model + " - Other") && l.Contains("skipped")), Is.True, string.Join("\n", sink.Lines));
            Assert.That(sink.Lines.Exists(l => l.Contains(Model + " - DOS 6.22") && l.Contains("name taken: overwrite")), Is.True, string.Join("\n", sink.Lines));
            MachineSetupStore store = new MachineSetupStore(_root);
            Assert.That(store.List(Key).Count, Is.EqualTo(3), "DOS 6.22, its old copy, Other");
            Assert.That(CopyOf(store, Key, "DOS 6.22"), Is.Not.Null);
            Assert.That(CopyOf(store, Key, "Other"), Is.Null, "skipped");

            string backup = Path.Combine(_temp, "pc" + MachineArchive.Extension);
            boot.Dispatcher.InvokeText("machine.export " + Model + " " + backup, boot.Context);
            boot.Dispatcher.InvokeText("machine.import new-name " + backup, boot.Context);
            Assert.That(sink.Errors, Is.Empty, string.Join("\n", sink.Errors));
            Assert.That(store.ReadSetup(Key, "Other (2)"), Is.Not.Null, "the backup's setups came in as new setups");
        }

        /// <summary>
        /// Machine "PC", type pcat486, with two setups: "DOS 6.22" (two drives with dos.img, one
        /// drive with an image from outside the machine folder, a chosen BIOS ROM, its own BIOS
        /// settings file) and "Other" (other.img); Media also holds unused.img. "DOS 6.22" is in use.
        /// </summary>
        private void MakeSetups(string machines)
        {
            string home = Path.Combine(machines, Folder);
            Directory.CreateDirectory(Path.Combine(home, "Media"));
            Directory.CreateDirectory(Path.Combine(home, "ROMs"));
            File.WriteAllBytes(Path.Combine(home, "Media", "dos.img"), Bytes(3000, 13));
            File.WriteAllBytes(Path.Combine(home, "Media", "other.img"), Bytes(2000, 11));
            File.WriteAllBytes(Path.Combine(home, "Media", "unused.img"), Bytes(2500, 17));
            File.WriteAllBytes(Path.Combine(home, "ROMs", "bios.rom"), Bytes(4096, 3));
            File.WriteAllBytes(Path.Combine(_elsewhere, "ext.img"), Bytes(1500, 5));

            string dos = Path.Combine(home, "Setups", Model, "DOS 6.22");
            Directory.CreateDirectory(Path.Combine(dos, "Nvram"));
            File.WriteAllBytes(Path.Combine(dos, "Nvram", "cmos.bin"), Bytes(64, 9));
            string ext = Path.Combine(_elsewhere, "ext.img").Replace("\\", "\\\\");
            File.WriteAllText(Path.Combine(dos, "setup.json"),
                "{\"Name\":\"DOS 6.22\",\"Model\":\"" + Model + "\",\"Description\":\"DOS from floppy\",\"Roms\":{\"bios\":\"bios.rom\"},"
                + "\"Storage\":{\"Disks\":[{\"SlotId\":\"fdc\",\"Unit\":0,\"Path\":\"dos.img\"},{\"SlotId\":\"fdc\",\"Unit\":1,\"Path\":\"dos.img\"},"
                + "{\"SlotId\":\"ide\",\"Unit\":0,\"Path\":\"" + ext + "\"}]}}");

            string other = Path.Combine(home, "Setups", Model, "Other");
            Directory.CreateDirectory(other);
            File.WriteAllText(Path.Combine(other, "setup.json"),
                "{\"Name\":\"Other\",\"Model\":\"" + Model + "\",\"Storage\":{\"Disks\":[{\"SlotId\":\"fdc\",\"Unit\":0,\"Path\":\"other.img\"}]}}");
            File.WriteAllText(Path.Combine(home, "setups-" + Model + ".json"), "{ \"Current\": \"DOS 6.22\" }");
        }

        /// <summary>A second machine type, "c64" in the folder "C64", with one setup "Default" that names no image.</summary>
        private void MakeSecondType()
        {
            string home = Path.Combine(_machines, SecondFolder);
            string setup = Path.Combine(home, "Setups", SecondModel, "Default");
            Directory.CreateDirectory(setup);
            File.WriteAllText(Path.Combine(setup, "setup.json"), "{\"Name\":\"Default\",\"Model\":\"" + SecondModel + "\"}");
            File.WriteAllText(Path.Combine(home, "setups-" + SecondModel + ".json"), "{ \"Current\": \"Default\" }");
        }

        /// <summary>The name of the dated old copy of a setup ("Name (old copy yyyy-MM-dd HHmm)"), or null.</summary>
        private static string? CopyOf(MachineSetupStore store, MachineConfigKey key, string name)
        {
            List<MachineSetupInfo> setups = store.List(key);
            for (int i = 0; i < setups.Count; i++)
            {
                if (setups[i].Name.StartsWith(name + " (old copy " + DateTime.Now.ToString("yyyy-MM-dd"), StringComparison.Ordinal)) return setups[i].Name;
            }
            return null;
        }

        /// <summary>A machine folder with ROMs, a disk, a setup and an empty folder.</summary>
        private string MakeMachine(string name)
        {
            string folder = Path.Combine(_machines, name);
            Directory.CreateDirectory(Path.Combine(folder, "ROMs"));
            Directory.CreateDirectory(Path.Combine(folder, "Media", "Empty"));
            Directory.CreateDirectory(Path.Combine(folder, "Setups", "macplus", "Default"));
            File.WriteAllBytes(Path.Combine(folder, "ROMs", "kernal.bin"), Bytes(8192, 7));
            File.WriteAllBytes(Path.Combine(folder, "Media", "disk 1.img"), Bytes(3000, 13));
            File.WriteAllText(Path.Combine(folder, "Setups", "macplus", "Default", "setup.json"), "{}\n\n");
            return folder;
        }

        private static MachineArchiveInfo Info()
        {
            return new MachineArchiveInfo { MachineTypes = new[] { "macplus", "maciici" }, Description = "A test Mac", AppVersion = "9.9.9" };
        }

        private static byte[] Bytes(int count, int seed)
        {
            byte[] b = new byte[count];
            for (int i = 0; i < count; i++) b[i] = (byte)((i * seed) ^ (i >> 8));
            return b;
        }

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            string[] files = Directory.GetFiles(from);
            for (int i = 0; i < files.Length; i++) File.Copy(files[i], Path.Combine(to, Path.GetFileName(files[i])));
            string[] dirs = Directory.GetDirectories(from);
            for (int i = 0; i < dirs.Length; i++) CopyFolder(dirs[i], Path.Combine(to, Path.GetFileName(dirs[i])));
        }

        private static void AssertSameFiles(string expected, string actual)
        {
            string[] want = Directory.GetFiles(expected, "*", SearchOption.AllDirectories);
            string[] got = Directory.GetFiles(actual, "*", SearchOption.AllDirectories);
            Assert.That(got.Length, Is.EqualTo(want.Length), "same number of files");
            for (int i = 0; i < want.Length; i++)
            {
                string inside = Path.GetRelativePath(expected, want[i]);
                string other = Path.Combine(actual, inside);
                Assert.That(File.Exists(other), Is.True, inside);
                Assert.That(File.ReadAllBytes(other), Is.EqualTo(File.ReadAllBytes(want[i])), inside);
            }
        }

        /// <summary>A catalogue with the one machine type the setup tests use.</summary>
        private sealed class OneMachineCatalogue : IMachineCatalogue
        {
            private readonly MachineCatalogueEntry[] _entries =
            {
                new MachineCatalogueEntry { Id = Model, DisplayName = "Test PC", FolderName = Folder },
            };

            public event CatalogueChanged? OnChanged;

            public IReadOnlyList<MachineCatalogueEntry> Entries => _entries;

            public void Rescan()
            {
                OnChanged?.Invoke(this);
            }

            public MachineCatalogueEntry? FindById(string id)
            {
                return string.Equals(id, Model, StringComparison.OrdinalIgnoreCase) ? _entries[0] : null;
            }

            public MachineCatalogueEntry? FindByDisplayName(string name)
            {
                return null;
            }
        }

        private sealed class Sink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public void WriteText(string text) { Lines.Add(text); }

            public void WriteLine(string line) { Lines.Add(line); }

            public void WriteError(string message) { Errors.Add(message); }

            public void WriteTable(ITableModel table) { }

            public void WriteTree(ITreeModel tree) { }

            public void WriteProgress(IProgressModel progress) { }
        }
    }
}
