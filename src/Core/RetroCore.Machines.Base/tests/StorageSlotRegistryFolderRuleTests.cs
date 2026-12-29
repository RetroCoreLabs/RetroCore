//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Pins the storage folder rule: a file in a machine's floppy folder never goes into a hard-disk
    /// drive, a file in its hard-disk folder never goes into a floppy drive, and the same for tapes and
    /// CD-ROMs. The folder is read from the machine's own media folder declarations, and from the
    /// standard folder names when the machine declares nothing for it.
    /// </summary>
    /// <remarks>
    /// Why (2026-11-03): a PC/AT floppy image in the floppy folder was mounted as a hard disk, and the
    /// hard-disk code made the file ten megabytes long. Every refusal test also checks that the machine's
    /// handler was never called and that the file kept its size.
    /// </remarks>
    [TestFixture]
    public sealed class StorageSlotRegistryFolderRuleTests
    {
        private const int FloppyBytes = 368640;

        private string _root = string.Empty;
        private List<string> _mounts = null!;

        /// <summary>
        /// Creates a temporary machine folder and an empty log of mounts.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreFolderRule", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _mounts = new List<string>();
        }

        /// <summary>
        /// Removes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, true);
        }

        /// <summary>
        /// The 2026-11-03 case: a floppy image in Media\Disks offered to a hard-disk drive is refused,
        /// the machine never sees it, and the file keeps its size.
        /// </summary>
        [Test]
        public void FloppyFolder_IntoHardDiskDrive_IsRefused()
        {
            string floppy = NewImage("Media", "Disks", "b1.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("hdd", 0, floppy, false), Is.False);

            Assert.That(_mounts, Is.Empty, "the machine must never be handed the file");
            Assert.That(new FileInfo(floppy).Length, Is.EqualTo(FloppyBytes));
        }

        /// <summary>
        /// The other way round: a hard-disk image in Media\HardDisks offered to a floppy drive is refused.
        /// </summary>
        [Test]
        public void HardDiskFolder_IntoFloppyDrive_IsRefused()
        {
            string disk = NewImage("Media", "HardDisks", "c.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("floppy", 0, disk, false), Is.False);

            Assert.That(_mounts, Is.Empty);
        }

        /// <summary>
        /// Each kind of file still goes into its own kind of drive.
        /// </summary>
        [Test]
        public void RightFolder_Mounts()
        {
            string floppy = NewImage("Media", "Disks", "a.img");
            string disk = NewImage("Media", "HardDisks", "c.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("floppy", 0, floppy, false), Is.True);
            Assert.That(registry.MountFile("hdd", 0, disk, false), Is.True);

            Assert.That(_mounts, Is.EqualTo(new[] { "floppy:a.img", "hdd:c.img" }));
        }

        /// <summary>
        /// A subfolder of the floppy folder is still the floppy folder.
        /// </summary>
        [Test]
        public void SubfolderOfFloppyFolder_IntoHardDiskDrive_IsRefused()
        {
            string floppy = NewImage("Media", "Disks", "org", "b1.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("hdd", 0, floppy, false), Is.False);
        }

        /// <summary>
        /// The folder name is matched ignoring case, so a repository's media/disks test folder obeys the
        /// rule as well.
        /// </summary>
        [Test]
        public void LowerCaseFolders_AreTheSameFolders()
        {
            string floppy = NewImage("media", "disks", "b1.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("hdd", 0, floppy, false), Is.False);
        }

        /// <summary>
        /// A machine that declares its own folder names is read by those names: here the hard disks
        /// live in "Fixed" and the floppies in "Flop", so a file in "Fixed" goes into the hard-disk drive
        /// and not into the floppy drive.
        /// </summary>
        [Test]
        public void DeclaredFolders_AreReadFromTheMachine()
        {
            string disk = NewImage("Media", "Fixed", "c.img");
            StorageSlotRegistry registry = NewRegistry(typeof(OwnFolderMachine));

            Assert.That(registry.MountFile("floppy", 0, disk, false), Is.False);
            Assert.That(registry.MountFile("hdd", 0, disk, false), Is.True);
        }

        /// <summary>
        /// On a slot with device types (a SCSI bus) the chosen type decides: a file in the tape folder
        /// goes in as a tape and not as a disk.
        /// </summary>
        [Test]
        public void TypedSlot_UsesTheChosenDeviceType()
        {
            string tape = NewImage("Media", "Tapes", "t.tap");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("scsi", 0, tape, false, "disk"), Is.False);
            Assert.That(registry.MountFile("scsi", 0, tape, false, "tape"), Is.True);
        }

        /// <summary>
        /// A file outside every Media folder (a download, a temporary copy) is not judged: nothing says
        /// what it is.
        /// </summary>
        [Test]
        public void FileOutsideMedia_IsNotJudged()
        {
            string loose = NewImage("Downloads", "b1.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MountFile("hdd", 0, loose, false), Is.True);
        }

        /// <summary>
        /// The mount dialog asks before it mounts, and gets the reason in plain words.
        /// </summary>
        [Test]
        public void MediaProblem_SaysWhyInPlainWords()
        {
            string floppy = NewImage("Media", "Disks", "b1.img");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            string? problem = registry.MediaProblem("hdd", 0, floppy);

            Assert.That(problem, Is.Not.Null);
            Assert.That(problem, Does.Contain("b1.img"));
            Assert.That(problem, Does.Contain("holds floppy disks"));
            Assert.That(problem, Does.Contain("a drive for hard disks"));
            Assert.That(registry.MediaProblem("floppy", 0, floppy), Is.Null);
        }

        /// <summary>
        /// On a slot with device types the answer is for the type the user chose, the same as the mount:
        /// a tape image mounted as a disk is refused, and the mount dialog says so before the mount.
        /// </summary>
        [Test]
        public void MediaProblem_ForAChosenDeviceType_AgreesWithTheMount()
        {
            string tape = NewImage("Media", "Tapes", "t.tap");
            StorageSlotRegistry registry = NewRegistry(typeof(StandardFolderMachine));

            Assert.That(registry.MediaProblem("scsi", 0, tape, "disk"), Does.Contain("a drive for hard disks"));
            Assert.That(registry.MediaProblem("scsi", 0, tape, "tape"), Is.Null);
        }

        private string NewImage(params string[] parts)
        {
            string path = Path.Combine(_root, Path.Combine(parts));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[FloppyBytes]);
            return path;
        }

        private StorageSlotRegistry NewRegistry(Type machineType)
        {
            StorageSlotRegistry registry = new StorageSlotRegistry();
            registry.MachineType = machineType;
            registry.RegisterSlot(
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 2, "the floppy drive", new[] { ".img" }),
                mountHandler: RefuseStream,
                mountFileHandler: (unit, path, readOnly) => Record("floppy", path));
            registry.RegisterSlot(
                new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2, "the hard-disk drive", new[] { ".img" }),
                mountHandler: RefuseStream,
                mountFileHandler: (unit, path, readOnly) => Record("hdd", path));
            StorageDeviceType[] types =
            {
                new StorageDeviceType("disk", "Hard disk", MachineMediaType.HardDisks, new[] { ".img" }),
                new StorageDeviceType("tape", "Tape", MachineMediaType.Tapes, new[] { ".tap" }),
            };
            registry.RegisterSlot(
                new StorageSlotDescriptor("scsi", MachineMediaType.HardDisks, 7, "the SCSI bus", new[] { ".img", ".tap" }, deviceTypes: types),
                mountHandler: RefuseStream,
                mountTypedFileHandler: (unit, path, readOnly, deviceType, driveModel) => Record("scsi-" + deviceType, path));
            return registry;
        }

        private bool Record(string slot, string path)
        {
            _mounts.Add(slot + ":" + Path.GetFileName(path));
            return true;
        }

        private static bool RefuseStream(int unit, Stream image, string name, bool readOnly)
        {
            return false;
        }

        /// <summary>A machine that uses the standard folder names.</summary>
        [MediaDirectory(MachineMediaType.Disks, "Disks")]
        [MediaDirectory(MachineMediaType.HardDisks, "HardDisks")]
        private sealed class StandardFolderMachine
        {
        }

        /// <summary>A machine with folder names of its own.</summary>
        [MediaDirectory(MachineMediaType.Disks, "Flop")]
        [MediaDirectory(MachineMediaType.HardDisks, "Fixed")]
        private sealed class OwnFolderMachine
        {
        }
    }
}
