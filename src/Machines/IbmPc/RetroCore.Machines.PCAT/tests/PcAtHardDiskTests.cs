//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Verifies that mounting an IDE hard disk on the PC/AT programs the CMOS fixed-disk
    /// type byte (register 0x12) to a standard AT drive type. Without this the 286 BIOS
    /// finds no hard disk at POST and INT 13h reports zero fixed disks — the reported
    /// "FDISK sees no C:" symptom.
    /// </summary>
    [TestFixture]
    public class PcAtHardDiskTests
    {
        private const int SectorSize = 512;

        [Test]
        public void Mounting_10mb_disk_sets_cmos_drive_type_1_on_C()
        {
            PcAt286Machine m = new PcAt286Machine();
            // A 10 MB blank image (under type-1's 20808 sectors → padded up to type 1).
            byte[] img = new byte[10 * 1024 * 1024];
            Assert.That(m.MountHardDisk(0, img, "hd10.img"), Is.True, "mount failed");

            byte cmos12 = m.Rtc.ReadRegisterDirect(0x12);
            Assert.That((cmos12 >> 4) & 0x0F, Is.EqualTo(1), "drive 0 (C:) should be CMOS fixed-disk type 1");
            Assert.That(cmos12 & 0x0F, Is.EqualTo(0), "drive 1 (D:) should remain absent (type 0)");
        }

        /// <summary>
        /// A 20 MB image (40,960 sectors) gets the drive type with the fewest sectors that holds it.
        /// </summary>
        /// <remarks>
        /// Until 2026-11-08 this test pinned type 2 (615 x 4 x 17 = 41,820 sectors), because the classic
        /// types 1, 2, 3, 4 and 17 were tried first. Ronny decided on 2026-11-08 that a disk gets the
        /// smallest type that holds it, so the expected type is now worked out from the types the installed
        /// BIOS offers. Measured that day: on this BIOS it is type 13, not type 2.
        /// </remarks>
        [Test]
        public void Mounting_20mb_disk_gets_the_smallest_type_that_holds_it()
        {
            PcAt286Machine m = new PcAt286Machine();
            const long imageSectors = 20L * 1024 * 1024 / SectorSize;
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageImageSize> sizes = m.GetImageSizes("hdd", 0);
            int expected = -1;
            long expectedSectors = long.MaxValue;
            for (int i = 0; i < sizes.Count; i++)
            {
                long sectors = (long)sizes[i].Cylinders * sizes[i].Heads * sizes[i].SectorsPerTrack;
                if (sectors >= imageSectors && sectors < expectedSectors)
                {
                    expectedSectors = sectors;
                    expected = int.Parse(sizes[i].Id, System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            TestContext.Out.WriteLine("smallest type holding 20 MB: " + expected + ", " + expectedSectors + " sectors");
            Assert.That(expected, Is.Not.EqualTo(-1), "the BIOS has a type that holds 20 MB");

            byte[] img = new byte[20 * 1024 * 1024];
            Assert.That(m.MountHardDisk(0, img, "hd20.img"), Is.True);

            byte cmos12 = m.Rtc.ReadRegisterDirect(0x12);
            int type = ((cmos12 >> 4) & 0x0F) == 0x0F ? m.Rtc.ReadRegisterDirect(0x19) : (cmos12 >> 4) & 0x0F;
            Assert.That(type, Is.EqualTo(expected), "20 MB gets the smallest drive type that holds it");
        }

        [Test]
        public void Mounting_master_and_slave_sets_both_cmos_nibbles()
        {
            PcAt286Machine m = new PcAt286Machine();
            Assert.That(m.MountHardDisk(0, new byte[10 * 1024 * 1024], "c.img"), Is.True);
            Assert.That(m.MountHardDisk(1, new byte[10 * 1024 * 1024], "d.img"), Is.True);

            byte cmos12 = m.Rtc.ReadRegisterDirect(0x12);
            Assert.That((cmos12 >> 4) & 0x0F, Is.EqualTo(1), "C: type 1");
            Assert.That(cmos12 & 0x0F, Is.EqualTo(1), "D: type 1");
        }
    }
}
