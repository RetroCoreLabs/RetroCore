//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// The Sun-3 SCSI <c>scsi</c> storage slot: one bus, targets 0-6, and a
    /// device type (disk, QIC tape, CD-ROM) chosen per target when media is
    /// mounted. Validates the StorageSlotRegistry contract surface without
    /// driving the PROM.
    /// </summary>
    [TestFixture]
    public sealed class Sun3MachineScsiStorageTests
    {
        [Test]
        public void ScsiSlot_IsRegistered_WithDiskTapeAndCdrom()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            var slots = machine.Storage.GetSlots();
            bool found = false;
            StorageSlotDescriptor scsi = default;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == Sun3Machine.ScsiSlotId) { scsi = slots[i]; found = true; break; }
            }
            Assert.That(found, Is.True, "Sun3Machine must register a 'scsi' storage slot.");
            Assert.That(scsi.MaxUnits, Is.EqualTo(7), "Sun-3 SCSI exposes target IDs 0..6 (ID 7 = host).");

            string[] types = new string[scsi.DeviceTypes!.Length];
            for (int i = 0; i < types.Length; i++) types[i] = scsi.DeviceTypes[i].Id;
            Assert.That(types, Is.EqualTo(new[] { "disk", "tape", "cdrom" }));
        }

        [Test]
        public void MountStream_AtUnit0_MarksSlotMounted()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            // Synthetic 1 MiB zero-filled in-memory disk. Just enough for
            // the slot machinery to see something attach.
            MemoryStream image = new MemoryStream(new byte[1 * 1024 * 1024]);

            bool mounted = machine.Storage.Mount("scsi", 0, image, "smoke.dsk", readOnly: false);
            Assert.That(mounted, Is.True, "Mount must succeed for a fresh slot.");
            Assert.That(machine.Storage.IsMounted("scsi", 0), Is.True);
            Assert.That(machine.GetScsiTargetDeviceType(0), Is.EqualTo("disk"), "a stream mount is a disk");
        }

        [Test]
        public void MountStream_AtHostId7_IsRejected()
        {
            // SCSI ID 7 is the host adapter's own ID. Mounting a target
            // there would race the initiator -- the registry must refuse.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            MemoryStream image = new MemoryStream(new byte[512]);

            bool mounted = machine.Storage.Mount("scsi", 7, image, "host-id.dsk", readOnly: false);
            Assert.That(mounted, Is.False, "Mounting on SCSI ID 7 (host) must fail.");
        }

        [Test]
        public void DoubleMountSameUnit_FailsSilently()
        {
            // A second mount on an already-populated unit returns false
            // instead of replacing the first medium.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            Assert.That(machine.Storage.Mount("scsi", 0, new MemoryStream(new byte[512]), "first", false), Is.True);
            Assert.That(machine.Storage.Mount("scsi", 0, new MemoryStream(new byte[512]), "second", false), Is.False);
            Assert.That(machine.Storage.IsMounted("scsi", 0), Is.True);
        }

        [Test]
        public void ConfigureFromArgs_MountFlag_MountsImage()
        {
            // Sun3 routes storage CLI flags through StorageArgParser:
            // --mount=scsi:0=path mounts a disk on target 0.
            string tmp = Path.Combine(Path.GetTempPath(),
                "sun3-scsi-cliarg-" + System.Guid.NewGuid().ToString("N") + ".dsk");
            File.WriteAllBytes(tmp, new byte[512]);
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            try
            {
                machine.ConfigureFromArgs(new[] { "--mount=scsi:0=" + tmp });
                Assert.That(machine.Storage.IsMounted("scsi", 0), Is.True,
                    "--mount=scsi:0=<path> must route through StorageArgParser to MountFile.");
                Assert.That(machine.GetScsiTargetDeviceType(0), Is.EqualTo("disk"));
            }
            finally
            {
                // Unmounting closes the image; the delete proves it did.
                machine.Storage.Unmount("scsi", 0);
                File.Delete(tmp);
            }
        }

        [Test]
        public void Unmount_ClearsSlot_AndAllowsReMount()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            machine.Storage.Mount("scsi", 0, new MemoryStream(new byte[512]), "first", false);
            Assert.That(machine.Storage.IsMounted("scsi", 0), Is.True);

            bool unmounted = machine.Storage.Unmount("scsi", 0);
            Assert.That(unmounted, Is.True);
            Assert.That(machine.Storage.IsMounted("scsi", 0), Is.False);

            // Re-mount on the freed unit must succeed.
            Assert.That(machine.Storage.Mount("scsi", 0, new MemoryStream(new byte[512]), "second", false), Is.True);
        }

        /// <summary>
        /// The file decides the device: a CPTP header makes a tape even with no
        /// extension (the SunOS 4.0.3 install tapes are named like
        /// "sunos403-1"), .iso makes a CD-ROM, anything else a disk. A target
        /// takes a different device only after its medium is ejected.
        /// </summary>
        [Test]
        public void MountFile_DeviceTypeFollowsTheFile_AndChangesAfterEject()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sun3-scsi-types-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string disk = Path.Combine(dir, "disk.img");
                File.WriteAllBytes(disk, new byte[4096]);
                string tapeNoExtension = Path.Combine(dir, "sunos403-1");
                byte[] cptp = new byte[64];
                byte[] header = System.Text.Encoding.ASCII.GetBytes("CPTP:BLK 032768\n");
                System.Array.Copy(header, cptp, header.Length);
                File.WriteAllBytes(tapeNoExtension, cptp);
                string cd = Path.Combine(dir, "sunos.iso");
                File.WriteAllBytes(cd, new byte[4096]);

                Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
                IStorageMountable storage = machine;
                Assert.That(storage.SuggestDeviceType("scsi", disk), Is.EqualTo("disk"));
                Assert.That(storage.SuggestDeviceType("scsi", tapeNoExtension), Is.EqualTo("tape"),
                    "a CPTP header means a tape whatever the name");
                Assert.That(storage.SuggestDeviceType("scsi", cd), Is.EqualTo("cdrom"));

                const int Target = 4;
                Assert.That(storage.MountFile("scsi", Target, disk, true), Is.True, "disk mounts");
                Assert.That(machine.GetScsiTargetDeviceType(Target), Is.EqualTo("disk"));
                Assert.That(storage.MountFile("scsi", Target, tapeNoExtension, true), Is.False,
                    "a target with media mounted must be ejected before it changes");
                Assert.That(storage.Unmount("scsi", Target), Is.True);
                Assert.That(storage.MountFile("scsi", Target, tapeNoExtension, true), Is.True, "tape mounts on the same target");
                Assert.That(machine.GetScsiTargetDeviceType(Target), Is.EqualTo("tape"));
                Assert.That(storage.Unmount("scsi", Target), Is.True);
                Assert.That(storage.MountFile("scsi", Target, cd, true), Is.True, "CD-ROM mounts on the same target");
                Assert.That(machine.GetScsiTargetDeviceType(Target), Is.EqualTo("cdrom"));
                Assert.That(storage.Unmount("scsi", Target), Is.True);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
