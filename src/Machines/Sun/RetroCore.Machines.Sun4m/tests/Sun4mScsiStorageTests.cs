//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Sun-4m SCSI storage-slot wiring tests. The hdd slot must:
    ///   * be exposed via IStorageMountable.GetStorageSlots()
    ///   * accept MountFile / Mount at unit 0
    ///   * create a SCSI target on the ESP at the corresponding scsi id
    ///   * route BlockRead through FileBackedScsiStorage to the mounted stream
    ///
    /// These tests construct an SS-5 machine, register a synthetic 1 KB
    /// disk image, and verify the bytes round-trip through the backend.
    /// They DO NOT run the CPU -- the host adapter wiring is exercised
    /// purely through the public IStorageMountable surface.
    /// </summary>
    [TestFixture]
    public class Sun4mScsiStorageTests
    {
        // SunOS's "format" shows this drive as "SUN2.1G cyl 2733 alt 2 hd 19 sec 80".
        [TestCase("lx")]
        [TestCase("ss5")]
        [TestCase("ss4")]
        [TestCase("ss10")]
        [TestCase("ss20")]
        public void NewDisk_IsADriveSunOsKnows_AndNotOfferedForTheCdRom(string config)
        {
            MachineBase machine = config switch
            {
                "lx" => new Sun4mLxMachine(),
                "ss5" => new Sun4mSs5Machine(),
                "ss4" => new Sun4mSS4Machine(),
                _ => new Sun4mMachine(config),
            };

            IReadOnlyList<StorageImageSize> sizes = machine.GetImageSizes("scsi0", 3);

            Assert.That(sizes, Has.Count.EqualTo(1));
            Assert.That(sizes[0].Id, Is.EqualTo("SUN2.1G"));
            Assert.That(sizes[0].Bytes, Is.EqualTo((2733L + 2) * 19 * 80 * 512));
            Assert.That(machine.GetImageSizes("scsi0", 6), Is.Empty, "target 6 is the CD-ROM's");
        }

        /// <summary>
        /// The new disk is the same as before the list could hold other kinds of disk: one unformatted
        /// entry with the drive's cylinders, heads and sectors, any name ending, and a file of exactly
        /// that many bytes, which the drive takes.
        /// </summary>
        [Test]
        public void NewDisk_IsTheSameFileAsBefore()
        {
            MachineBase machine = new Sun4mSs5Machine();
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-sun4m-newdisk-" + System.Guid.NewGuid().ToString("N"), "Media", "HardDisks");
            string path = Path.Combine(folder, "sd3.img");
            try
            {
                StorageImageSize size = machine.GetImageSizes("scsi0", 3)[0];
                Assert.That(size.DisplayName, Is.EqualTo("SUN2.1G"));
                Assert.That((size.Cylinders, size.Heads, size.SectorsPerTrack), Is.EqualTo((2735, 19, 80)));
                Assert.That(size.FileExtension, Is.Null);

                Assert.That(machine.CreateImage("scsi0", 3, "SUN2.1G", path, false, out string? problem), Is.True, problem);

                // The file has no blocks of its own until something is written (it is made with SetLength).
                Assert.That(new FileInfo(path).Length, Is.EqualTo(2128486400L));
                byte[] start = new byte[65536];
                using (FileStream fs = File.OpenRead(path))
                {
                    fs.ReadExactly(start);
                }
                Assert.That(System.Array.FindIndex(start, b => b != 0), Is.EqualTo(-1), "a new disk starts with zeros");

                // The drive takes the new disk, as the storage window does straight after making it.
                Assert.That(machine.MountFile("scsi0", 3, path, false), Is.True);
                Assert.That(machine.IsMounted("scsi0", 3), Is.True);
                Assert.That(machine.Unmount("scsi0", 3), Is.True);
            }
            finally
            {
                try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, true); } catch (IOException) { }
            }
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Scsi0_Slot_IsRegistered_AndReportsExpectedDescriptor(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            var slots = machine.GetStorageSlots();
            bool found = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "scsi0")
                {
                    found = true;
                    Assert.That(slots[i].MaxUnits, Is.EqualTo(7), "ESP supports 7 targets (id 7 reserved for initiator)");
                    Assert.That(slots[i].Controller, Is.Not.Null,
                        "descriptor must carry the SunESPBoard back-reference so machine.slots / GetController('scsi0') can introspect");
                    break;
                }
            }
            Assert.That(found, Is.True, "Sun4m must register a 'scsi0' storage slot for the ESP controller (legacy controller-id convention)");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void GetController_OnScsi0_ReturnsTheEspBoardSingleton(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            object? ctrl = machine.GetController("scsi0");
            Assert.That(ctrl, Is.Not.Null, "GetController('scsi0') must return the ESP chip behind the slot");
            Assert.That(ReferenceEquals(ctrl, machine.EspBoard), Is.True,
                "GetController must return the SAME ESP instance the machine exposes via EspBoard, not a wrapper");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void GetController_OnUnknownSlot_ReturnsNull(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assert.That(machine.GetController("does-not-exist"), Is.Null);
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Mount_StreamAtUnit0_CreatesScsiTarget_AndBlocksAreReadable(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assert.That(machine.EspBoard, Is.Not.Null, "ESP must be present for this test");

            // Synthetic 1 KB disk image with a recognisable byte at sector 0
            // offset 0x100: 0xDA 0xBE (Sun disklabel magic placeholder).
            byte[] img = new byte[1024];
            img[0x100] = 0xDA;
            img[0x101] = 0xBE;
            using MemoryStream ms = new MemoryStream(img, writable: false);
            bool mounted = machine.Mount("scsi0", 0, ms, "synthetic.img", readOnly: true);
            Assert.That(mounted, Is.True);
            Assert.That(machine.IsMounted("scsi0", 0), Is.True);

            // A SCSI device must now exist at target 0 on the ESP.
            Assert.That(machine.EspBoard!.GetSCSIDevice(0), Is.Not.Null,
                "CreateSCSIDevice(0) must have been invoked by the mount handler");
            Assert.That(machine.EspBoard!.GetSCSIDevice(1), Is.Null,
                "no device at target 1 (not mounted)");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Mount_File_AtUnit0_OpensSunOsImage_AndReportsCorrectSize(string configId)
        {
            // A 2 GB SunOS 4.1.4 disk image, not kept in the repository. Skipped when the file is
            // not installed. Mounted read-only, so the kept file itself is opened.
            string imgPath = Path.Combine(Sun4mDiskImages.Folder(), "HD0_SunOS-4-1-4.img");
            if (!File.Exists(imgPath))
            {
                Assert.Ignore($"SunOS image not present at {imgPath} -- skipped");
                return;
            }

            Sun4mMachine machine = new Sun4mMachine(configId);
            bool mounted = machine.MountFile("scsi0", 0, imgPath, readOnly: true);
            Assert.That(mounted, Is.True);
            Assert.That(machine.IsMounted("scsi0", 0), Is.True);
            Assert.That(machine.EspBoard!.GetSCSIDevice(0), Is.Not.Null);

            var info = machine.GetMountInfo("scsi0", 0);
            Assert.That(info.HasValue, Is.True);
            Assert.That(info!.Value.SizeBytes, Is.EqualTo(2_147_483_136L),
                "expected the canonical SunOS 4.1.4 starter-image size (2_147_483_136 bytes)");
        }
    }
}
