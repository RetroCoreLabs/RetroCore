//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Tiki100;

using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Verifies the TIKI-100 exposes floppy + hard-disk storage slots and that images attach through
    /// the standard <see cref="IStorageMountable"/> path (the host UI's attach surface).
    /// </summary>
    [TestFixture]
    public sealed class Tiki100StorageSlotTests
    {
        /// <summary>
        /// The machine advertises a floppy slot (Disks, 2 units) and a hard-disk slot (HardDisks, 2 units).
        /// </summary>
        [Test]
        public void ExposesFloppyAndHardDiskSlots()
        {
            Tiki100Machine machine = new Tiki100Machine();
            IStorageMountable mountable = machine;

            IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();

            StorageSlotDescriptor? floppy = FindSlot(slots, "floppy");
            StorageSlotDescriptor? hdd = FindSlot(slots, "hdd");

            Assert.That(floppy.HasValue, Is.True, "no floppy slot registered");
            Assert.That(floppy!.Value.MediaCategory, Is.EqualTo(MachineMediaType.Disks));
            Assert.That(floppy.Value.MaxUnits, Is.EqualTo(2));

            Assert.That(hdd.HasValue, Is.True, "no hard-disk slot registered");
            Assert.That(hdd!.Value.MediaCategory, Is.EqualTo(MachineMediaType.HardDisks));
            Assert.That(hdd.Value.MaxUnits, Is.EqualTo(2));
        }

        /// <summary>
        /// What the format program of the machine (NYPLATE) does with a track. It writes it with the chip's
        /// Write Track command, a byte each time the status asks for one; the sectors in that stream are on
        /// the disk after it. Then it reads a sector to see whether it can be read, takes none of the bytes
        /// and waits for BUSY to go.
        /// </summary>
        [Test]
        public void FormattingATrackThroughThePorts_PutsItsSectorsInTheImage()
        {
            const int sectorSize = 512;
            const int sectors = 10;
            const int track = 1;
            const byte old = 0x55;
            byte[] image = new byte[40 * 2 * sectors * sectorSize];
            System.Array.Fill(image, old);
            string path = Path.Combine(Path.GetTempPath(), "retrocore-tiki-" + System.Guid.NewGuid().ToString("N") + ".dsk");
            File.WriteAllBytes(path, image);
            Tiki100Machine machine = new Tiki100Machine();
            try
            {
                Assert.That(machine.MountFile("floppy", 0, path, false), Is.True);
                FormatTrack(machine, track, sectors, sectorSize);
                machine.StorageManager.Unmount("floppy0", 0);
                image = File.ReadAllBytes(path);
            }
            finally
            {
                machine.StorageManager.Unmount("floppy0", 0);
                File.Delete(path);
            }

            for (int i = 0; i < image.Length; i++)
            {
                bool formatted = i / (2 * sectors * sectorSize) == track && i / (sectors * sectorSize) % 2 == 0;
                Assert.That(image[i], Is.EqualTo(formatted ? 0xE5 : old), $"byte {i} of the image");
            }
        }

        private static void FormatTrack(Tiki100Machine machine, byte track, int sectors, int sectorSize)
        {
            List<byte> stream = new List<byte>();
            Append(stream, 0x4E, 60);
            for (int sector = 1; sector <= sectors; sector++)
            {
                Append(stream, 0x00, 12);
                Append(stream, 0xF5, 3);
                stream.Add(0xFE);
                stream.Add(track);
                stream.Add(0);
                stream.Add((byte)sector);
                stream.Add(2); // 512 bytes
                stream.Add(0xF7);
                Append(stream, 0x4E, 22);
                Append(stream, 0x00, 12);
                Append(stream, 0xF5, 3);
                stream.Add(0xFB);
                Append(stream, 0xE5, sectorSize);
                stream.Add(0xF7);
                Append(stream, 0x4E, 20);
            }

            // The processor goes round in one place while the test uses the ports.
            machine.Bus.WriteMemory(0x8000, 0x18);  // JR $
            machine.Bus.WriteMemory(0x8001, 0xFE);
            machine.Z80.Registers.PC = 0x8000;

            machine.Bus.WriteIO(0x1C, 0x21);  // drive 0, motor on, double density
            machine.Bus.WriteIO(0x10, 0x08);  // Restore
            WaitNotBusy(machine);
            machine.Bus.WriteIO(0x13, track);
            machine.Bus.WriteIO(0x10, 0x18);  // Seek
            WaitNotBusy(machine);
            machine.Bus.WriteIO(0x10, 0xF4);  // Write Track
            int given = 0;
            byte status;
            for (int guard = 0; ((status = machine.Bus.ReadIO(0x10)) & 0x01) != 0 && guard < 1_000_000; guard++)
            {
                if ((status & 0x02) != 0)
                {
                    machine.Bus.WriteIO(0x13, given < stream.Count ? stream[given] : (byte)0x4E);
                    given++;
                }
                machine.Run(1);
            }

            Assert.That(given, Is.InRange(stream.Count, 7_000), "the chip asks for the bytes of one turn");
            Assert.That(status, Is.Zero, "no error");

            machine.Bus.WriteIO(0x12, 1);
            machine.Bus.WriteIO(0x10, 0x88);  // Read Sector
            WaitNotBusy(machine);
            Assert.That(machine.Bus.ReadIO(0x10) & 0x98, Is.Zero, "the bits the program looks at");
        }

        private static void WaitNotBusy(Tiki100Machine machine)
        {
            for (int guard = 0; (machine.Bus.ReadIO(0x10) & 0x01) != 0; guard++)
            {
                Assert.That(guard, Is.LessThan(1_000_000), "the command ends by itself");
                machine.Run(1);
            }
        }

        private static void Append(List<byte> stream, byte value, int count)
        {
            for (int i = 0; i < count; i++) stream.Add(value);
        }

        /// <summary>
        /// A hard-disk image mounts through the slot and reports as mounted, then ejects cleanly.
        /// </summary>
        [Test]
        public void MountAndEject_HardDisk_ThroughSlot()
        {
            Tiki100Machine machine = new Tiki100Machine();
            IStorageMountable mountable = machine;

            // A small zeroed image is enough — the HDD path stores raw 512-byte sectors.
            byte[] image = new byte[512 * 32];
            using MemoryStream stream = new MemoryStream(image);

            bool mounted = mountable.Mount("hdd", 0, stream, "test.img", readOnly: false);
            Assert.That(mounted, Is.True, "hard-disk mount failed");
            Assert.That(mountable.IsMounted("hdd", 0), Is.True, "hard disk not reported mounted");

            MountedMediaInfo? info = mountable.GetMountInfo("hdd", 0);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Value.Name, Is.EqualTo("test.img"));

            Assert.That(mountable.Unmount("hdd", 0), Is.True, "unmount failed");
            Assert.That(mountable.IsMounted("hdd", 0), Is.False, "hard disk still mounted after eject");
        }

        /// <summary>
        /// A sector that a program writes through the controller's ports is in the file that was mounted
        /// through the slot, at once and after the disk is taken out.
        /// </summary>
        [Test]
        public void SectorWrittenToTheHardDisk_IsInTheFile()
        {
            const int sectorSize = 512;
            const int track = 3;
            const int sector = 5; // counted from 1
            const int sectorsPerTrack = 32; // two heads of 16
            string path = Path.Combine(Path.GetTempPath(), "retrocore-tiki-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(path, new byte[8 * sectorsPerTrack * sectorSize]);
            Tiki100Machine machine = new Tiki100Machine();
            try
            {
                Assert.That(machine.MountFile("hdd", 0, path, false), Is.True);
                machine.Bus.WriteIO(0x26, 0x00); // first drive, head 0
                machine.Bus.WriteIO(0x24, track);
                machine.Bus.WriteIO(0x25, 0);
                machine.Bus.WriteIO(0x23, sector);
                machine.Bus.WriteIO(0x27, 0x30); // Write Sector
                for (int i = 0; i < sectorSize; i++) machine.Bus.WriteIO(0x20, 0xA7);
                Assert.That(machine.Unmount("hdd", 0), Is.True);

                byte[] file = File.ReadAllBytes(path);
                int start = (track * sectorsPerTrack + sector - 1) * sectorSize;
                for (int i = 0; i < file.Length; i++)
                {
                    bool written = i >= start && i < start + sectorSize;
                    Assert.That(file[i], Is.EqualTo(written ? 0xA7 : 0), $"byte {i} of the file");
                }
            }
            finally
            {
                machine.StorageManager.Unmount("hdd0", 0);
                File.Delete(path);
            }
        }

        /// <summary>
        /// Finds a slot by id, or returns null.
        /// </summary>
        /// <param name="slots">
        /// The slot list.
        /// </param>
        /// <param name="slotId">
        /// The slot id to find.
        /// </param>
        /// <returns>
        /// The matching descriptor, or <c>null</c>.
        /// </returns>
        private static StorageSlotDescriptor? FindSlot(IReadOnlyList<StorageSlotDescriptor> slots, string slotId)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == slotId)
                {
                    return slots[i];
                }
            }

            return null;
        }
    }
}
