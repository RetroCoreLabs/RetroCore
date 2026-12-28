//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// What a program in a machine writes to a disk that was mounted from a file is in that file. The
    /// storage manager is written to as the machine's own disk controller does it.
    /// </summary>
    /// <remarks>
    /// Every disk here is made by the test in a temporary folder: a user's own image is never written.
    /// </remarks>
    [TestFixture]
    public sealed class GuestWritesReachTheFileTests
    {
        private const int Position = 4096;

        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "guest-writes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, recursive: true);

        // Machine, slot, unit, the controller and the device on it, the file and its size.
        private static readonly object[] s_drives =
        {
            new object[] { typeof(RetroCore.Machines.PCAT.PcAt286Machine), "floppy", 1, "pcat-fdc", 1, "work.img", 1474560 },
            new object[] { typeof(RetroCore.Machines.PCXT.PcXtMachine), "floppy", 0, "xt-fdc", 0, "work.img", 368640 },
            new object[] { typeof(RetroCore.Machines.BBCMicro.BBCMicroMachine), "disk", 1, "bbc-floppy1", 0, "work.ssd", 204800 },
            new object[] { typeof(RetroCore.Machines.Dragon.Dragon32Machine), "disk", 0, "dragondos-floppy0", 0, "work.dsk", 184320 },
            new object[] { typeof(RetroCore.Machines.Dragon.Dragon64Machine), "disk", 1, "dragondos-floppy1", 0, "work.dsk", 184320 },
            new object[] { typeof(RetroCore.Machines.AtariST.AtariSTMachine), "acsi0", 0, "acsi0", 0, "work.img", 1048576 },
            new object[] { typeof(RetroCore.Machines.Tiki100.Tiki100Machine), "floppy", 1, "floppy1", 0, "work.dsk", 204800 },
            new object[] { typeof(RetroCore.Machines.Tiki100.Tiki100Machine), "hdd", 1, "hdd0", 1, "work.img", 1048576 },
            new object[] { typeof(RetroCore.Machines.Coco.Coco3Machine), "ide", 1, "coco-ide1", 0, "work.img", 1048576 },
            new object[] { typeof(RetroCore.Machines.Coco.Coco3Machine), "disk", 3, "coco-floppy3", 0, "work.dsk", 161280 },
            new object[] { typeof(RetroCore.Machines.MacClassic.MacClassicMachine), "floppy", 0, "floppy0", 0, "work.img", 819200 },
            new object[] { typeof(RetroCore.Machines.MacClassic.MacClassicMachine), "floppy", 1, "floppy0", 1, "work.img", 819200 },
        };

        /// <summary>
        /// Write, eject, look into the file, and put it in again.
        /// </summary>
        [TestCaseSource(nameof(s_drives))]
        public void WrittenSector_IsInTheFile_AndThereAgain(Type model, string slot, int unit, string controller, int device, string name, int size)
        {
            string path = Make(name, size);
            byte[] sector = new byte[256];
            for (int i = 0; i < sector.Length; i++) sector[i] = (byte)(255 - i);

            MachineBase machine = Create(model);
            Assert.That(machine.MountFile(slot, unit, path, false), Is.True);
            Assert.That(machine.MountNote(slot, unit), Is.Null);
            machine.StorageManager.WriteBlock(controller, device, Position, sector);
            Assert.That(machine.Unmount(slot, unit), Is.True);
            Assert.That(machine.IsMounted(slot, unit), Is.False);

            byte[] file = File.ReadAllBytes(path);
            Assert.That(file.Length, Is.EqualTo(size), "the file keeps its size");
            Assert.That(file.AsSpan(Position, sector.Length).ToArray(), Is.EqualTo(sector));

            Assert.That(machine.MountFile(slot, unit, path, false), Is.True, "again");
            Assert.That(machine.StorageManager.ReadBlock(controller, device, Position, sector.Length), Is.EqualTo(sector));

            // One disk, one writer: another machine is told why it cannot have it.
            MachineBase other = Create(model);
            Assert.That(other.MountFile(slot, unit, path, false), Is.False, "the disk is in use");
            Assert.That(other.MediaProblem(slot, unit, path), Is.Not.Null.And.Not.Empty);
            Assert.That(other.IsMounted(slot, unit), Is.False);

            machine.ReleaseMedia();
            Assert.That(other.MountFile(slot, unit, path, false), Is.True, "the first machine is closed");
            other.ReleaseMedia();
        }

        /// <summary>
        /// A file marked read-only gives a write-protected disk, and the user is told.
        /// </summary>
        [TestCaseSource(nameof(s_drives))]
        public void FileMarkedReadOnly_IsAWriteProtectedDisk(Type model, string slot, int unit, string controller, int device, string name, int size)
        {
            string path = Make(name, size);
            byte[] before = File.ReadAllBytes(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                MachineBase machine = Create(model);
                Assert.That(machine.MountFile(slot, unit, path, false), Is.True);
                Assert.That(machine.StorageManager.GetDeviceInfo(controller, device)!.IsReadOnly, Is.True);
                Assert.That(machine.MountNote(slot, unit), Does.Contain("write-protected"));
                Assert.That(() => machine.StorageManager.WriteBlock(controller, device, Position, new byte[256]), Throws.Exception);
                machine.ReleaseMedia();
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        /// <summary>
        /// A PC/XT told to keep its disks in memory does so with floppies too.
        /// </summary>
        [Test]
        public void PcXtWithDisksInMemory_LeavesTheFileAlone()
        {
            string path = Make("work.img", 368640);
            byte[] before = File.ReadAllBytes(path);
            RetroCore.Machines.PCXT.PcXtMachine machine = new RetroCore.Machines.PCXT.PcXtMachine();
            machine.ConfigureFromArgs(new[] { "--storage=ram" });
            Assert.That(machine.MountFile("floppy", 0, path, false), Is.True);
            machine.StorageManager.WriteBlock("xt-fdc", 0, Position, new byte[256]);
            machine.ReleaseMedia();
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        private string Make(string name, int size)
        {
            string path = Path.Combine(_folder, name);
            byte[] bytes = new byte[size];
            Array.Fill(bytes, (byte)0xE5);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static MachineBase Create(Type model) => (MachineBase)Activator.CreateInstance(model)!;
    }
}
