//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The fixed-disk type a mounted hard disk gets in the CMOS, checked against the drive
    /// table inside the BIOS that is installed.
    /// </summary>
    /// <remarks>
    /// The geometries below were read out of the BIOS images on 2026-11-02, from the table at
    /// F000:E401. Before that date every disk over 62 MB was given type 47, which no BIOS was
    /// told about: a 64 MB MINIX disk looped on a divide by zero in its master boot record.
    /// Needs the DTK 386 BIOS (3cto001.bin) and the Award 286 BIOS (sweep_award286.rom) in the
    /// PC/AT ROMs folder, and fails when they are not there.
    /// </remarks>
    [TestFixture]
    public class PcAtHardDiskTypeTests
    {
        private const int SectorSize = 512;

        // The list of new disks of the DTK 386 BIOS, as the code gave it before the list could hold
        // other kinds of disk (see Dtk386_NewDiskList_IsTheSameAsBefore).
        private const int NewDiskListCount = 45;
        private const string NewDiskListSha256 = "70CA2B508666D50445A17631E22DAEC87DB7137CD06049BCE5B3309DEA216C76";

        [Test]
        public void Dtk386_64MbDisk_GetsType28_InTheExtendedTypeByte()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");

            Assert.That(machine.MountHardDisk(0, new byte[64 * 1024 * 1024], "64mb.img"), Is.True);

            // DTK type 28 = 1024 cylinders, 8 heads, 17 sectors: the smallest type that holds
            // 131072 sectors. 28 does not fit a nibble: 0x12 says 15, 0x19 holds 28.
            Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(0x0F), "CMOS 0x12 drive C nibble");
            Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(28), "CMOS 0x19 drive C type");
            AssertChecksum(machine);
        }

        [Test]
        public void Award286_64MbDisk_GetsType43_FromItsOwnTable()
        {
            // The same disk on the Award 286 BIOS: its table differs from the DTK one, and
            // its smallest type holding 131072 sectors is 43 (1024 cylinders, 5 heads, 26 sectors).
            PcAt286Machine machine = NewMachine<PcAt286Machine>(PcAtTestBios.New286("sweep_award286.rom"), "sweep_award286.rom");

            Assert.That(machine.MountHardDisk(0, new byte[64 * 1024 * 1024], "64mb.img"), Is.True);

            Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(0x0F));
            Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(43));
            AssertChecksum(machine);
        }

        [Test]
        public void Dtk386_10MbDisk_GetsType1_AndNoExtendedType()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");

            Assert.That(machine.MountHardDisk(0, new byte[10 * 1024 * 1024], "hd10.img"), Is.True);

            Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(1));
            Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(0));
            AssertChecksum(machine);
        }

        [Test]
        public void Dtk386_Unmount_ClearsTheExtendedType()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            Assert.That(machine.MountHardDisk(0, new byte[64 * 1024 * 1024], "64mb.img"), Is.True);

            Assert.That(machine.UnmountHardDisk(0), Is.True);

            Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(0));
            Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(0));
            AssertChecksum(machine);
        }

        /// <summary>
        /// A file mount never changes the file's size, even though the drive gets the bigger geometry of
        /// type 28. Changed 2026-11-03 by Ronny's decision ("no image file ever changes size"): until then
        /// this test pinned the file growing to the type's size, and before 2026-11-02 it grew to 504 MB.
        /// </summary>
        [Test]
        public void Dtk386_FileMount_NeverGrowsTheFile()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string path = Path.Combine(Path.GetTempPath(), "retrocore-hdtype-" + System.Guid.NewGuid().ToString("N") + ".img");
            const long size = 64L * 1024 * 1024;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.CreateNew)) fs.SetLength(size);

                Assert.That(machine.MountHardDiskFile(0, path), Is.True);
                Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(28), "the drive still gets type 28");
                machine.UnmountHardDisk(0);

                Assert.That(new FileInfo(path).Length, Is.EqualTo(size), "the file keeps its size");
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        /// <summary>
        /// The hard-disk slot offers every drive type of the DTK table as a new disk size, with that type's
        /// geometry; type 28 is 1024 x 8 x 17.
        /// </summary>
        [Test]
        public void Dtk386_NewDiskSizes_AreTheBiosDriveTypes()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");

            IReadOnlyList<RetroCore.Abstractions.Storage.StorageImageSize> sizes = machine.GetImageSizes("hdd", 0);

            bool found28 = false;
            for (int i = 0; i < sizes.Count; i++)
            {
                Assert.That(sizes[i].Id, Is.Not.EqualTo("15"), "type 15 is reserved");
                if (sizes[i].Id == "28")
                {
                    found28 = true;
                    Assert.That((sizes[i].Cylinders, sizes[i].Heads, sizes[i].SectorsPerTrack), Is.EqualTo((1024, 8, 17)));
                }
            }
            Assert.That(found28, Is.True);
        }

        /// <summary>
        /// A new disk made at type 28 is exactly that type's size, and mounts as type 28 without being
        /// touched.
        /// </summary>
        [Test]
        public void Dtk386_NewDisk_IsExactlyTheType_AndMountsAsIt()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-newdisk-" + System.Guid.NewGuid().ToString("N"), "Media", "HardDisks");
            string path = Path.Combine(folder, "c.img");
            try
            {
                Assert.That(machine.CreateImage("hdd", 0, "28", path, false, out string? problem), Is.True, problem);
                long bytes = 1024L * 8 * 17 * SectorSize;
                Assert.That(new FileInfo(path).Length, Is.EqualTo(bytes));

                Assert.That(machine.MountHardDiskFile(0, path), Is.True);
                Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(28));
                machine.UnmountHardDisk(0);
                Assert.That(new FileInfo(path).Length, Is.EqualTo(bytes));
            }
            finally
            {
                try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// The list of new hard disks is the same list as before the list could hold other kinds of
        /// disk: same ids, names, cylinders, heads, sectors and bytes, no fixed name ending, in the
        /// same order. Each is an unformatted disk.
        /// </summary>
        /// <remarks>
        /// The expected text was printed by this test from the code as it was before the change.
        /// </remarks>
        [Test]
        public void Dtk386_NewDiskList_IsTheSameAsBefore()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");

            IReadOnlyList<StorageImageSize> sizes = machine.GetImageSizes("hdd", 0);

            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < sizes.Count; i++)
            {
                StorageImageSize z = sizes[i];
                text.Append(z.Id).Append('|').Append(z.DisplayName).Append('|')
                    .Append(z.Cylinders).Append('x').Append(z.Heads).Append('x').Append(z.SectorsPerTrack).Append('|')
                    .Append(z.Bytes).Append('|').Append(z.FileExtension ?? "any").Append(';');
            }
            string sum = System.Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())));
            Assert.That(sizes.Count, Is.EqualTo(NewDiskListCount), text.ToString());
            Assert.That(sum, Is.EqualTo(NewDiskListSha256), text.ToString());
        }

        /// <summary>
        /// A new raw disk is zeros of exactly the drive type, and a new fixed VHD is the same zeros
        /// followed by a trailer that holds the type's cylinders, heads and sectors.
        /// </summary>
        [Test]
        public void Dtk386_NewDisk_IsZeros_AndTheVhdTrailerHoldsTheType()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-newdisk-" + System.Guid.NewGuid().ToString("N"), "Media", "HardDisks");
            string raw = Path.Combine(folder, "c.img");
            string vhd = Path.Combine(folder, "c.vhd");
            const long bytes = 306L * 4 * 17 * SectorSize;
            try
            {
                Assert.That(machine.CreateImage("hdd", 0, "1", raw, false, out string? problem), Is.True, problem);
                Assert.That(machine.CreateImage("hdd", 0, "1", vhd, true, out problem), Is.True, problem);

                byte[] rawBytes = File.ReadAllBytes(raw);
                Assert.That(rawBytes.Length, Is.EqualTo(bytes));
                Assert.That(System.Array.FindIndex(rawBytes, b => b != 0), Is.EqualTo(-1), "a new raw disk is all zeros");

                byte[] vhdBytes = File.ReadAllBytes(vhd);
                Assert.That(vhdBytes.Length, Is.EqualTo(bytes + 512));
                Assert.That(System.Array.FindIndex(vhdBytes, 0, (int)bytes, b => b != 0), Is.EqualTo(-1), "the disk part of a new VHD is all zeros");
                using MemoryStream stream = new MemoryStream(vhdBytes);
                Assert.That(RetroCore.Machines.Base.Storage.FixedVhd.Probe(stream, out RetroCore.Machines.Base.Storage.FixedVhdFooter footer, out _),
                    Is.EqualTo(RetroCore.Machines.Base.Storage.VhdProbeResult.Fixed));
                Assert.That((footer.Cylinders, footer.Heads, footer.SectorsPerTrack), Is.EqualTo((306, 4, 17)));
                Assert.That(footer.DiskBytes, Is.EqualTo(bytes));
                Assert.That(footer.FooterBytes, Is.EqualTo(512));
            }
            finally
            {
                try { Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// A fixed VHD of type 1 mounts as type 1: the trailer is not counted as disk, so the disk is
        /// exactly 306 x 4 x 17 sectors, and the file keeps its size.
        /// </summary>
        [Test]
        public void Dtk386_FixedVhd_MountsAsItsDiskBytes()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string path = Path.Combine(Path.GetTempPath(), "retrocore-vhd-" + System.Guid.NewGuid().ToString("N") + ".vhd");
            try
            {
                RetroCore.Machines.Base.Storage.FixedVhd.Create(path, 306, 4, 17);
                long before = new FileInfo(path).Length;

                Assert.That(machine.MountHardDiskFile(0, path), Is.True);
                Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(1), "type 1 in the drive C nibble");
                machine.UnmountHardDisk(0);

                Assert.That(new FileInfo(path).Length, Is.EqualTo(before));
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        [Test]
        public void Dtk386_DiskBiggerThanEveryType_IsRefused_AndTheFileIsLeftAlone()
        {
            // The DTK table's biggest type is 42 (1023 x 15 x 17 = 260865 sectors, about 127 MB).
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string path = Path.Combine(Path.GetTempPath(), "retrocore-hdtype-" + System.Guid.NewGuid().ToString("N") + ".img");
            const long size = 200L * 1024 * 1024;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.CreateNew)) fs.SetLength(size);

                Assert.That(machine.MountHardDiskFile(0, path), Is.False, "no drive type holds 200 MB");

                Assert.That(new FileInfo(path).Length, Is.EqualTo(size), "the file must not be changed");
                Assert.That(machine.Rtc.ReadRegisterDirect(0x12) >> 4, Is.EqualTo(0), "no drive C in the CMOS");
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        /// <summary>
        /// A 40 MB file matches no drive type exactly. It gets the type with the fewest sectors that holds
        /// it, and the user is told on screen that the end of the drive is not in the file.
        /// </summary>
        /// <remarks>
        /// Decided by Ronny on 2026-11-08 ("closest type and an on-screen warning"). Until then the classic
        /// types were tried first in the order 1, 2, 3, 4, 17, so this file became type 4 (940 x 8 x 17,
        /// 62 MB) although type 17 (977 x 5 x 17, 41 MB) holds it, and the only notice was a log line.
        /// Measured 2026-11-08: with the old order this test fails with type 4 where the DTK table's
        /// smallest fit is type 34. The expected type is worked out from the drive types this BIOS
        /// offers, so the test does not depend on knowing its table.
        /// </remarks>
        [Test]
        public void Dtk386_40MbFile_GetsTheSmallestTypeThatHoldsIt_AndAWarning()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string path = Path.Combine(Path.GetTempPath(), "retrocore-hdtype-" + System.Guid.NewGuid().ToString("N") + ".img");
            const long size = 40L * 1024 * 1024;
            const long fileSectors = size / SectorSize;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.CreateNew)) fs.SetLength(size);

                IReadOnlyList<StorageImageSize> sizes = machine.GetImageSizes("hdd", 0);
                int expected = -1;
                long expectedSectors = long.MaxValue;
                for (int i = 0; i < sizes.Count; i++)
                {
                    long sectors = (long)sizes[i].Cylinders * sizes[i].Heads * sizes[i].SectorsPerTrack;
                    if (sectors >= fileSectors && sectors < expectedSectors)
                    {
                        expectedSectors = sectors;
                        expected = int.Parse(sizes[i].Id, System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                Assert.That(expected, Is.Not.EqualTo(-1), "the BIOS has a type that holds 40 MB");
                Assert.That(expectedSectors, Is.LessThan(940L * 8 * 17), "a type smaller than type 4 holds 40 MB (type 17 does)");

                Assert.That(machine.MountHardDiskFile(0, path), Is.True);

                Assert.That(DriveCType(machine), Is.EqualTo(expected), "the smallest type that holds the file");
                string? note = machine.MountNote("hdd", 0);
                Assert.That(note, Is.Not.Null, "the user is told the file does not match the drive type");
                Assert.That(note, Does.Contain(Path.GetFileName(path)));
                Assert.That(note, Does.Contain("type " + expected.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                AssertChecksum(machine);

                machine.UnmountHardDisk(0);
                Assert.That(machine.MountNote("hdd", 0), Is.Null, "the warning goes with the disk");
                Assert.That(new FileInfo(path).Length, Is.EqualTo(size), "the file keeps its size");
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        /// <summary>
        /// A file of exactly a drive type's size (type 4, 940 x 8 x 17) gets that type and no warning.
        /// </summary>
        [Test]
        public void Dtk386_FileOfExactlyType4_GetsType4_AndNoWarning()
        {
            PcAt386Machine machine = NewMachine<PcAt386Machine>(PcAtTestBios.New386("3cto001.bin"), "3cto001.bin");
            string path = Path.Combine(Path.GetTempPath(), "retrocore-hdtype-" + System.Guid.NewGuid().ToString("N") + ".img");
            const long size = 940L * 8 * 17 * SectorSize;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.CreateNew)) fs.SetLength(size);

                Assert.That(machine.MountHardDiskFile(0, path), Is.True);

                Assert.That(DriveCType(machine), Is.EqualTo(4));
                Assert.That(machine.MountNote("hdd", 0), Is.Null);
                machine.UnmountHardDisk(0);
            }
            finally
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        // Drive C's fixed-disk type: the CMOS 0x12 high nibble, or CMOS 0x19 when the nibble is 15.
        private static int DriveCType(PcAtMachineBase machine)
        {
            int nibble = machine.Rtc.ReadRegisterDirect(0x12) >> 4;
            return nibble == 0x0F ? machine.Rtc.ReadRegisterDirect(0x19) : nibble;
        }

        // The BIOS slot must have resolved to the named file: the expected types are that BIOS's.
        private static T NewMachine<T>(T machine, string biosFile) where T : PcAtMachineBase
        {
            string? resolved = null;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "bios" && report[i].IsSatisfied) resolved = report[i].ResolvedPath;
            }
            Assert.That(resolved, Is.Not.Null, "A system BIOS must be in the PC/AT ROMs folder.");
            Assert.That(Path.GetFileName(resolved), Is.EqualTo(biosFile).IgnoreCase,
                "These expected drive types are the ones in " + biosFile + ".");
            return machine;
        }

        private static void AssertChecksum(PcAtMachineBase machine)
        {
            int sum = 0;
            for (int i = 0x10; i <= 0x2D; i++) sum += machine.Rtc.ReadRegisterDirect(i);
            int stored = (machine.Rtc.ReadRegisterDirect(0x2E) << 8) | machine.Rtc.ReadRegisterDirect(0x2F);
            Assert.That(stored, Is.EqualTo(sum), "CMOS checksum over 0x10-0x2D");
        }
    }
}
