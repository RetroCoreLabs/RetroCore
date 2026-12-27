//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System.IO;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Two machines that share a folder must not share their settings.
    /// </summary>
    /// <remarks>
    /// <para><b>The fault this pins</b></para>
    /// Machines share a folder when they share ROMs and disk images, and every Macintosh does:
    /// the 128K, 512K, Plus, SE and IIci all declare <c>FolderName = "Macintosh"</c>. Settings
    /// were keyed on that folder alone, so all five had ONE file between them and whatever one
    /// was configured with, the rest inherited.
    ///
    /// <para>Measured 2026-09-08, that was not cosmetic. The Mac IIci inherited the compact
    /// Macintosh's 800K System floppy on its floppy drive, and with that image mounted it never
    /// finished booting: at 375 million instructions it was still in ROM on a grey screen, where
    /// the same machine carrying only its own hard disk had reached the System. One model's disk
    /// stopped another model booting, through a file neither was told it shared.</para>
    ///
    /// <para>These tests use a throwaway root directory, so they assert on real files being
    /// written and read rather than on an in-memory cache that could hide the whole problem.</para>
    /// </remarks>
    [TestFixture]
    public class PerModelMachineConfigTests
    {
        /// <summary>Folder shared by every Macintosh model.</summary>
        private const string SharedFolder = "Macintosh";

        private string _root = string.Empty;

        /// <summary>
        /// Creates an empty configuration root for one test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "retrocore-cfg-" + Path.GetRandomFileName());
            Directory.CreateDirectory(_root);
        }

        /// <summary>
        /// Removes the throwaway configuration root.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // A locked file must not fail the test it has nothing to do with.
            }
        }

        /// <summary>
        /// Builds one mounted-image entry.
        /// </summary>
        /// <param name="slotId">Slot the image is mounted in.</param>
        /// <param name="path">Image path.</param>
        /// <returns>The mount record.</returns>
        private static MountedImage Mount(string slotId, string path)
        {
            return new MountedImage { SlotId = slotId, Unit = 0, Path = path, ReadOnly = false };
        }


        /// <summary>
        /// Builds the folder-to-models map the migration takes.
        /// </summary>
        /// <param name="folderName">
        /// The folder.
        /// </param>
        /// <param name="machineIds">
        /// Ids of the models that use it.
        /// </param>
        /// <returns>
        /// A one-entry map.
        /// </returns>
        private static System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>>
            Folders(string folderName, params string[] machineIds)
        {
            return new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>
            {
                [folderName] = machineIds,
            };
        }

        /// <summary>
        /// Path of a folder's settings file as written before the split.
        /// </summary>
        /// <param name="folderName">
        /// The folder.
        /// </param>
        /// <returns>
        /// Absolute path of the old file.
        /// </returns>
        private string LegacyPath(string folderName)
        {
            return Path.Combine(_root, "Machines", folderName, MachineConfigMigration.LegacyFileName);
        }

        /// <summary>
        /// Writes a settings file in the shape used before configuration was split per model.
        /// </summary>
        /// <param name="folderName">
        /// Folder to write it in.
        /// </param>
        /// <remarks>
        /// Paths use forward slashes purely so the JSON needs no escaping. A backslash starts an
        /// escape sequence in JSON, and an earlier version of this helper wrote one that was not
        /// valid — the file then failed to parse, the loader quietly returned an empty config, and
        /// the test read that as "nothing was inherited". It looked like the code under test was
        /// behaving; it was the fixture that was broken.
        /// </remarks>
        private void WriteLegacyFile(string folderName)
        {
            string folder = Path.Combine(_root, "Machines", folderName);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "config.json"),
                "{\"Storage\":{\"Disks\":[{\"SlotId\":\"floppy\",\"Unit\":0,"
                + "\"Path\":\"" + OutsideFile("Disks/SystemTools.img") + "\",\"ReadOnly\":false}]},"
                + "\"Cartridge\":\"" + OutsideFile("carts/game.crt") + "\","
                + "\"Options\":{\"absolute-mouse\":\"false\"},"
                + "\"Ports\":{\"serial0\":{\"Kind\":\"null\"}}}");
        }

        /// <summary>
        /// The full path of a file outside the machine's media folder, on the system the test runs
        /// on, with forward slashes ("C:/own.d64" on Windows, "/own.d64" elsewhere). "C:/..." is a
        /// full path on Windows only; elsewhere the settings take it as a name inside the media folder.
        /// </summary>
        /// <param name="path">The path from the root of the drive.</param>
        /// <returns>The full path. The file does not exist; the settings do not look for it.</returns>
        private static string OutsideFile(string path)
        {
            return Path.GetPathRoot(Path.GetTempPath())!.Replace('\\', '/') + path;
        }

        /// <summary>
        /// A disk mounted on one model must not appear on another in the same folder.
        /// </summary>
        [Test]
        public void ADiskMountedOnOneModel_DoesNotAppearOnAnother()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);
            MachineConfigKey plus = new MachineConfigKey(SharedFolder, "macplus");
            MachineConfigKey iici = new MachineConfigKey(SharedFolder, "macIIci");

            config.Machines.SetMachineStorage(plus, new[] { Mount("floppy", @"C:\Disks\SystemTools.img") });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            config.Machines.SaveSetup(plus, out _);

            MountedImage[]? onTheIIci = config.Machines.GetMachine(iici).Storage?.Disks;
            Assert.That(onTheIIci, Is.Null.Or.Empty,
                "the IIci picked up a disk mounted on the Mac Plus. That is the fault that stopped "
                + "it booting: an 800K compact-Mac System floppy on a 68030 machine that has no "
                + "business booting it.");
        }

        /// <summary>
        /// Each model's settings survive independently across a reload.
        /// </summary>
        /// <remarks>
        /// Reads through a second service instance so the assertion is about the files on disk,
        /// not about one service's cache.
        /// </remarks>
        [Test]
        public void EachModelKeepsItsOwnSettingsOnDisk()
        {
            MachineConfigKey plus = new MachineConfigKey(SharedFolder, "macplus");
            MachineConfigKey iici = new MachineConfigKey(SharedFolder, "macIIci");

            RetroCoreConfigService writer = new RetroCoreConfigService(_root);
            writer.Machines.SetMachineStorage(plus, new[] { Mount("floppy", @"C:\Disks\SystemTools.img") });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            writer.Machines.SaveSetup(plus, out _);
            writer.Machines.SetMachineStorage(iici, new[] { Mount("scsi", @"C:\Disks\hd1.img") });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            writer.Machines.SaveSetup(iici, out _);

            RetroCoreConfigService reader = new RetroCoreConfigService(_root);

            MountedImage[]? plusDisks = reader.Machines.GetMachine(plus).Storage?.Disks;
            MountedImage[]? iiciDisks = reader.Machines.GetMachine(iici).Storage?.Disks;

            Assert.That(plusDisks, Is.Not.Null.And.Length.EqualTo(1));
            Assert.That(plusDisks![0].SlotId, Is.EqualTo("floppy"),
                "the Mac Plus lost its own floppy.");

            Assert.That(iiciDisks, Is.Not.Null.And.Length.EqualTo(1));
            Assert.That(iiciDisks![0].SlotId, Is.EqualTo("scsi"),
                "the IIci lost its own hard disk, or gained the Plus's floppy.");
        }

        /// <summary>
        /// A shared folder's old file is set aside, not handed to a model.
        /// </summary>
        /// <remarks>
        /// Nothing records which of the five Macintosh models wrote it, so giving it to whichever
        /// one starts first is a guess — and that guess is what left a compact Macintosh floppy
        /// mounted on a IIci that then would not boot. It is renamed rather than deleted, because
        /// it holds paths the user chose.
        /// </remarks>
        [Test]
        public void InASharedFolder_TheOldFileIsSetAsideAndReachesNobody()
        {
            WriteLegacyFile(SharedFolder);

            int moved = MachineConfigMigration.Run(_root, Folders(SharedFolder, "mac128", "macplus", "macIIci"));

            Assert.That(moved, Is.EqualTo(1), "the old file should have been moved exactly once.");
            Assert.That(File.Exists(LegacyPath(SharedFolder)), Is.False,
                "the old file must not be left where the loader would find it.");
            Assert.That(File.Exists(LegacyPath(SharedFolder) + MachineConfigMigration.UnassignedSuffix), Is.True,
                "it must be kept, not deleted — it holds paths the user chose.");

            RetroCoreConfigService config = new RetroCoreConfigService(_root);
            MachineConfig iici = config.Machines.GetMachine(new MachineConfigKey(SharedFolder, "macIIci"));

            Assert.That(iici.Storage?.Disks, Is.Null.Or.Empty, "the IIci must not inherit a disk.");
            Assert.That(iici.Cartridge, Is.Null, "a cartridge is media, exactly like a disk.");
            Assert.That(config.Machines.GetMachineOptions(new MachineConfigKey(SharedFolder, "macIIci")), Is.Empty,
                "options are declared per machine class and must not cross models.");
            Assert.That(config.Machines.GetMachinePorts(new MachineConfigKey(SharedFolder, "macIIci")), Is.Empty,
                "a port binding ties one model to real hardware.");
        }

        /// <summary>
        /// A folder with one model keeps everything, under that model's name.
        /// </summary>
        /// <remarks>
        /// This is most of the catalogue, and the reason the rule is not simply "set everything
        /// aside": where nothing else uses the folder the old file is unambiguously that model's,
        /// so moving it across costs the user nothing.
        /// </remarks>
        [Test]
        public void WithOneModelInTheFolder_TheOldFileBecomesThatModelsFile()
        {
            WriteLegacyFile("C64");

            int moved = MachineConfigMigration.Run(_root, Folders("C64", "c64"));

            Assert.That(moved, Is.EqualTo(1));
            Assert.That(File.Exists(LegacyPath("C64")), Is.False, "the old file should have moved.");

            MachineConfigKey c64 = new MachineConfigKey("C64", "c64");
            RetroCoreConfigService config = new RetroCoreConfigService(_root);
            MachineConfig loaded = config.Machines.GetMachine(c64);

            Assert.That(loaded.Storage?.Disks, Is.Not.Null.And.Length.EqualTo(1),
                "the sole occupant of a folder must keep its disks.");
            Assert.That(loaded.Cartridge, Is.EqualTo(OutsideFile("carts/game.crt")),
                "the sole occupant must keep its cartridge.");
            Assert.That(config.Machines.GetMachineOptions(c64).ContainsKey("absolute-mouse"), Is.True,
                "the sole occupant must keep its options.");
        }

        /// <summary>
        /// Running the migration again does nothing.
        /// </summary>
        /// <remarks>
        /// It runs on every launch, so a second pass must be a no-op. If it were not, a later
        /// launch could move a model's live settings out from under it.
        /// </remarks>
        [Test]
        public void RunningItTwice_ChangesNothingTheSecondTime()
        {
            WriteLegacyFile("C64");

            Assert.That(MachineConfigMigration.Run(_root, Folders("C64", "c64")), Is.EqualTo(1));
            Assert.That(MachineConfigMigration.Run(_root, Folders("C64", "c64")), Is.Zero,
                "a second pass must find nothing to do.");
        }

        /// <summary>
        /// A model that already has its own settings does not have them overwritten.
        /// </summary>
        [Test]
        public void AModelWithItsOwnSettings_KeepsThem()
        {
            MachineConfigKey c64 = new MachineConfigKey("C64", "c64");
            RetroCoreConfigService saver = new RetroCoreConfigService(_root);
            saver.Machines.SetMachineStorage(c64, new[] { Mount("disk", OutsideFile("own.d64")) });
            // Settings reach disk only when the setup is saved (machine setups, decision 2, 2026-11-18).
            saver.Machines.SaveSetup(c64, out _);
            WriteLegacyFile("C64");

            MachineConfigMigration.Run(_root, Folders("C64", "c64"));

            MountedImage[]? disks = new RetroCoreConfigService(_root).Machines.GetMachine(c64).Storage?.Disks;
            Assert.That(disks, Is.Not.Null.And.Length.EqualTo(1));
            Assert.That(disks![0].Path, Is.EqualTo(OutsideFile("own.d64")),
                "the model's newer settings were replaced by the older shared file.");
        }

        /// <summary>
        /// An invalid key is ignored rather than writing a stray file.
        /// </summary>
        [Test]
        public void WithNoMachineAttached_NothingIsWritten()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);

            config.Machines.SetMachineStorage(default, new[] { Mount("floppy", @"C:\Disks\x.img") });

            string machines = Path.Combine(_root, "Machines");
            Assert.That(Directory.Exists(machines) && Directory.GetFiles(machines, "*.json", SearchOption.AllDirectories).Length > 0,
                Is.False,
                "a call with no machine attached must be ignored, not persisted somewhere odd.");
        }
    }
}
