//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Buses.SCSI;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The disk file of a CMD HD goes in and out through the drive slot like the disk of every other
    /// drive, and its front panel works by name. No test here runs the drive's ROM.
    /// </summary>
    [TestFixture]
    public sealed class CmdHdStorageTests
    {
        private const string SlotId = "drive";

        // Device 9 is unit 1 of the bay.
        private const int Device = 9;
        private const int Unit = 1;

        private string _folder = string.Empty;

        /// <summary>Makes a folder for the disk files.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "rc-cmdhd-storage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>Removes the folder.</summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// A new disk made at a size the drive offers is put in, shown, written to, taken out, and the
        /// file is let go of. The power of the drive goes off and on each time: its RAM is empty.
        /// </summary>
        /// <summary>
        /// The new disks of a CMD HD are the same as before the list could hold other kinds of disk:
        /// four unformatted entries that are only a number of sectors, each ending in .dhd; the file
        /// is zeros of exactly that size, and a VHD is refused.
        /// </summary>
        [Test]
        public void NewDisks_AreTheSameFilesAsBefore()
        {
            StorageSlotRegistry storage = NewStorage(out _);

            IReadOnlyList<StorageImageSize> sizes = storage.GetImageSizes(SlotId, Unit);

            string[] ids = { "HD-20", "HD-40", "HD-100", "HD-200" };
            string[] names = { "CMD HD-20", "CMD HD-40", "CMD HD-100", "CMD HD-200" };
            CmdHdModel[] models = { CmdHdModel.Hd20, CmdHdModel.Hd40, CmdHdModel.Hd100, CmdHdModel.Hd200 };
            Assert.That(sizes, Has.Count.EqualTo(4));
            for (int i = 0; i < 4; i++)
            {
                Assert.That(sizes[i].Id, Is.EqualTo(ids[i]));
                Assert.That(sizes[i].DisplayName, Is.EqualTo(names[i]));
                Assert.That(sizes[i].HasGeometry, Is.False);
                Assert.That(sizes[i].FileExtension, Is.EqualTo(".dhd"));
                Assert.That(sizes[i].Bytes, Is.EqualTo(CmdHdDiskImage.BytesOf(models[i])));
            }
            Assert.That(sizes[0].Bytes, Is.EqualTo(20000256L), "HD-20: the first whole sector count above 20 000 000 bytes");

            string path = Path.Combine(_folder, "same.dhd");
            Assert.That(storage.CreateImage(SlotId, Unit, "HD-20", path, false, out string? problem), Is.True, problem);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.EqualTo(20000256));
            Assert.That(Array.FindIndex(bytes, b => b != 0), Is.EqualTo(-1), "a new disk is all zeros");

            string vhd = Path.Combine(_folder, "same-vhd.dhd");
            Assert.That(storage.CreateImage(SlotId, Unit, "HD-20", vhd, true, out problem), Is.False);
            Assert.That(problem, Is.EqualTo("this drive takes no VHD file"));
            Assert.That(File.Exists(vhd), Is.False);
        }

        [Test]
        public void ANewDisk_IsMade_PutIn_AndTakenOut()
        {
            StorageSlotRegistry storage = NewStorage(out CmdHdDrive drive);
            string path = Path.Combine(_folder, "hd.dhd");

            IReadOnlyList<StorageImageSize> sizes = storage.GetImageSizes(SlotId, Unit);
            Assert.That(sizes, Has.Count.EqualTo(4));
            Assert.That(sizes[0].Id, Is.EqualTo("HD-20"));
            Assert.That(sizes[0].HasGeometry, Is.False);
            Assert.That(storage.GetImageSizes(SlotId, 0), Is.Empty, "a floppy drive offers none");
            Assert.That(storage.CreateImage(SlotId, Unit, "hd-20", path, false, out string? problem), Is.True, problem);
            Assert.That(new FileInfo(path).Length, Is.EqualTo(CmdHdDiskImage.BytesOf(CmdHdModel.Hd20)));

            drive.Poke(0x1000, 0x55);
            Assert.That(storage.MountFile(SlotId, Unit, path, false), Is.True);
            Assert.That(drive.Peek(0x1000), Is.Zero, "the power went off and on");
            Assert.That(drive.Image!.SectorCount, Is.EqualTo(CmdHdDiskImage.SectorsOf(CmdHdModel.Hd20)));
            Assert.That(storage.GetMountInfo(SlotId, Unit)!.Value.Name, Is.EqualTo("hd.dhd"));
            Assert.That(storage.GetMountInfo(SlotId, Unit)!.Value.IsReadOnly, Is.False);
            drive.Image.Write(0, new byte[] { 1, 2, 3 });

            // The same file again, now read-only: the drive has it open itself.
            Assert.That(storage.MountFile(SlotId, Unit, path, true), Is.True);
            Assert.That(drive.Image!.IsReadOnly, Is.True);
            Assert.That(storage.GetMountInfo(SlotId, Unit)!.Value.IsReadOnly, Is.True);
            Assert.That(drive.Image.Read(0, 3), Is.EqualTo(new byte[] { 1, 2, 3 }));

            drive.Poke(0x1000, 0x55);
            Assert.That(storage.Unmount(SlotId, Unit), Is.True);
            Assert.That(drive.Image, Is.Null);
            Assert.That(drive.Peek(0x1000), Is.Zero, "the power went off and on");
            Assert.That(storage.IsMounted(SlotId, Unit), Is.False);
            using FileStream alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.That(alone.Length, Is.EqualTo(CmdHdDiskImage.BytesOf(CmdHdModel.Hd20)));
        }

        /// <summary>
        /// FORMAT UNIT goes by the cylinders of the disk, so they cover the file that was put in: no
        /// sector is left out and no cylinder is past the end.
        /// </summary>
        [Test]
        public void TheCylinders_FollowTheSizeOfTheDiskPutIn()
        {
            StorageSlotRegistry storage = NewStorage(out CmdHdDrive drive);
            // The drive holds its disk file open until it is disposed, and Windows does not delete a
            // folder with an open file in it: the tear-down failed with "used by another process".
            using CmdHdDrive closesItsDiskFile = drive;
            for (int i = 0; i < 2; i++)
            {
                CmdHdModel model = i == 0 ? CmdHdModel.Hd100 : CmdHdModel.Hd20;
                string path = Path.Combine(_folder, i + ".dhd");
                CmdHdDiskImage.CreateBlank(path, model);
                Assert.That(storage.MountFile(SlotId, Unit, path, false), Is.True);

                SCSIDeviceConfig disk = ((ISCSIConfigurable)drive.ScsiDisk).Config;
                long perCylinder = disk.Heads * disk.SectorsPerTrack;
                Assert.That(disk.Cylinders * perCylinder, Is.GreaterThanOrEqualTo(CmdHdDiskImage.SectorsOf(model)));
                Assert.That((disk.Cylinders - 1) * perCylinder, Is.LessThan(CmdHdDiskImage.SectorsOf(model)));
            }
        }

        /// <summary>What cannot be put in is refused with the reason, and the disk that is in stays in.</summary>
        [Test]
        public void WhatDoesNotFit_IsRefusedWithTheReason()
        {
            StorageSlotRegistry storage = NewStorage(out CmdHdDrive drive);
            // The drive holds its disk file open until it is disposed, and Windows does not delete a
            // folder with an open file in it: the tear-down failed with "used by another process".
            using CmdHdDrive closesItsDiskFile = drive;
            string good = Path.Combine(_folder, "good.dhd");
            string used = Path.Combine(_folder, "used.dhd");
            string empty = Path.Combine(_folder, "empty.dhd");
            string floppy = Path.Combine(_folder, "game.d64");
            CmdHdDiskImage.CreateBlank(good, 16);
            CmdHdDiskImage.CreateBlank(used, 16);
            File.WriteAllBytes(empty, Array.Empty<byte>());
            File.WriteAllBytes(floppy, BlankCbmDisk.Build35());
            Assert.That(storage.MountFile(SlotId, Unit, good, false), Is.True);

            using CmdHdDiskImage other = CmdHdDiskImage.Open(used);
            AssertRefused(storage, Unit, used, "used.dhd");
            AssertRefused(storage, Unit, empty, "empty");
            AssertRefused(storage, Unit, floppy, ".dhd");
            AssertRefused(storage, Unit, _folder, "no folder");
            AssertRefused(storage, 0, good, "CMD HD");
            Assert.That(drive.HoldsFile(good), Is.True);
            Assert.That(storage.GetMountInfo(SlotId, Unit)!.Value.Name, Is.EqualTo("good.dhd"));

            using (MemoryStream bytes = new MemoryStream(new byte[512]))
            {
                Assert.That(storage.Mount(SlotId, Unit, bytes, "bytes.dhd", false), Is.False, "bytes with no file");
            }
            Assert.That(storage.CreateImage(SlotId, Unit, "HD-20", Path.Combine(_folder, "new.img"), false, out string? name), Is.False);
            Assert.That(name, Does.Contain(".dhd"));
            Assert.That(storage.CreateImage(SlotId, Unit, "HD-20", Path.Combine(_folder, "new.dhd"), true, out string? vhd), Is.False);
            Assert.That(vhd, Does.Contain("VHD"));
        }

        /// <summary>A disk file named at the attach is shown as the disk of the unit.</summary>
        [Test]
        public void ADiskFileNamedAtTheAttach_IsShown()
        {
            IecDriveBay bay = NewBay();
            string path = Path.Combine(_folder, "attach.dhd");
            IecDeviceOptions options = Options();
            options.HardDiskPath = path;
            options.HardDiskModel = "HD-20";
            Assert.That(bay.AttachIecDevice(Device, IecDeviceFactory.KindCmdHd, options), Is.True);

            Assert.That(bay.GetMountInfo(SlotId, Unit)!.Value.Name, Is.EqualTo("attach.dhd"));
            Assert.That(bay.Unmount(SlotId, Unit), Is.True);
            Assert.That(bay.IsMounted(Unit), Is.False);
        }

        /// <summary>With no boot ROM installed no drive is built, and the text names the folder and the file.</summary>
        [Test]
        public void NoRomInstalled_ThrowsNamingTheFolderAndTheFileName()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_folder, _folder))
            {
                FileNotFoundException? error = Assert.Throws<FileNotFoundException>(
                    () => IecDeviceFactory.Create(IecDeviceFactory.KindCmdHd, Device, IecDeviceOptions.None));

                Assert.That(error!.Message, Does.Contain("CMD HD hard drive"));
                Assert.That(error.Message, Does.Contain("cmd_hd_bootrom_v280.bin"));
                Assert.That(error.Message, Does.Contain("32768 bytes"));
                Assert.That(error.Message, Does.Contain(Path.Combine(_folder, "Drives", "CMDHD", "ROMs")));
            }
        }

        /// <summary>
        /// Each button of the panel reaches the port bit the ROM reads (8255 port B: bit 1 SWAP 8, bit 2
        /// SWAP 9, bit 3 WRITE PROTECT, 0 while held), and the buttons that are RESET start the drive again.
        /// </summary>
        /// <param name="id">The button.</param>
        /// <param name="held">The bits that are 0 after the press.</param>
        /// <param name="resets">Whether it starts the drive again.</param>
        [TestCase("reset", 0x00, true)]
        [TestCase("SWAP8", 0x02, false)]
        [TestCase("swap9", 0x04, false)]
        [TestCase("writeprotect", 0x08, false)]
        [TestCase("install", 0x06, true)]
        [TestCase("configure", 0x08, true)]
        public void PanelButton_ReachesThePortBit(string id, int held, bool resets)
        {
            NewStorage(out CmdHdDrive drive);
            using (drive)
            {
                drive.Poke(0x8803, 0x92);   // 8255: ports A and B in
                drive.Poke(0x8F00, 0x00);   // every lamp lit

                Assert.That(OperatorPanels.FindKey(drive.FrontPanel, id)!.Press(null), Does.EndWith("pressed."));

                bool wasReset = drive.LampLatch != 0x00;
                drive.Poke(0x8803, 0x92);
                Assert.That(~drive.Peek(0x8801) & 0x0E, Is.EqualTo(held));
                Assert.That(wasReset, Is.EqualTo(resets));
            }
        }

        /// <summary>
        /// The lamps carry the names on the drive and follow the lamp latch; the bus finds the panel by the
        /// device number, and no other device has one.
        /// </summary>
        [Test]
        public void PanelLamps_FollowTheLatch_AndTheBusFindsThePanel()
        {
            IecDriveBay bay = NewBay(out IECBus bus);
            Assert.That(bay.AttachIecDevice(Device, IecDeviceFactory.KindCmdHd, Options()), Is.True);
            Assert.That(bus.FrontPanelOf(8), Is.Null, "a built-in drive has no buttons");
            IIecFrontPanel panel = bus.FrontPanelOf(Device)!;
            using CmdHdDrive drive = (CmdHdDrive)panel;

            string[] names = { "ACTIVITY", "ERROR", "SWAP 8", "SWAP 9", "GEOS", "WRITE PROTECT" };
            int[] bits = { 0, 1, 2, 3, 6, 7 };
            for (int i = 0; i < names.Length; i++)
            {
                drive.Poke(0x8F00, (byte)~(1 << bits[i]));
                Assert.That(Lit(panel), Is.EqualTo(names[i]));
            }
            Assert.That(OperatorPanels.FindKey(panel.FrontPanel, "power"), Is.Null);
        }

        private static string Lit(IIecFrontPanel panel)
        {
            List<string> lit = new List<string>();
            for (int i = 0; i < panel.FrontPanel.Count; i++)
            {
                if (panel.FrontPanel[i] is OperatorLamp lamp && lamp.IsLit) lit.Add(lamp.Label);
            }
            return string.Join(", ", lit);
        }

        private static void AssertRefused(StorageSlotRegistry storage, int unit, string path, string reason)
        {
            Assert.That(storage.MountFile(SlotId, unit, path, false), Is.False, path);
            Assert.That(storage.MediaProblem(SlotId, unit, path), Does.Contain(reason));
        }

        // An all-zero ROM: no look in the data folder, and nothing here runs it.
        private static IecDeviceOptions Options() => new IecDeviceOptions { RomBytes = new byte[CmdHdDrive.RomImageSize] };

        private static IecDriveBay NewBay() => NewBay(out _);

        // A bay wired for the real-ROM drives, as the C64 and the C128 do it.
        private static IecDriveBay NewBay(out IECBus bus)
        {
            SCSIConfigurableHDDRegistration.Register();
            bus = new IECBus();
            IecRealRomDrives drives = new IecRealRomDrives(4, () => { });
            IecDriveBay.SpecialHooks hooks = new IecDriveBay.SpecialHooks
            {
                OnAttachSpecial = (_, device, _, unit) =>
                {
                    if (device is not LleDriveBoard board) return false;
                    drives.Add(unit, board);
                    return true;
                },
                IsSpecialUnit = drives.Holds,
                MountSpecialUnit = drives.Mount,
                MountSpecialStream = drives.MountBytes,
                UnmountSpecialUnit = drives.Unmount,
            };
            IecDriveBay bay = new IecDriveBay(bus, 8, 4, SlotId, "Drives", new[] { ".d64", ".dhd" },
                () => IecDeviceFactory.Catalogue, () => { }, () => { }, hooks);
            drives.UseBay(bay);
            return bay;
        }

        // The storage of a machine with a CMD HD on device 9.
        private static StorageSlotRegistry NewStorage(out CmdHdDrive drive)
        {
            IecDriveBay bay = NewBay(out IECBus bus);
            Assert.That(bay.AttachIecDevice(Device, IecDeviceFactory.KindCmdHd, Options()), Is.True);
            drive = (CmdHdDrive)bus.FrontPanelOf(Device)!;
            StorageSlotRegistry storage = new StorageSlotRegistry();
            storage.RegisterSlots(bay);
            return storage;
        }
    }
}
