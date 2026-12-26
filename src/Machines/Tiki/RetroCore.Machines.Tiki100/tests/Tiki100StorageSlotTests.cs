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
