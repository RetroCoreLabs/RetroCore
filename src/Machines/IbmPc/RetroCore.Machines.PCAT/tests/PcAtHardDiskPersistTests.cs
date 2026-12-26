//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Verifies the PC/AT hard disk is FILE-BACKED: a sector written in one session is still
    /// present after unmounting and re-mounting the same image file. Before this, the disk
    /// was mounted in-memory, so FDISK / FORMAT were lost on every restart (the disk came up
    /// blank each boot — "can't dir C:").
    /// </summary>
    [TestFixture]
    public class PcAtHardDiskPersistTests
    {
        private const string ControllerId = "pcat-ide0";

        [Test]
        public void HardDiskFile_persists_a_written_sector_across_remount()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "pcat-persist-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(tmp, new byte[10 * 1024 * 1024]);   // blank 10 MB

            byte[] pattern = new byte[512];
            for (int i = 0; i < 512; i++) pattern[i] = (byte)(i ^ 0x5A);

            try
            {
                // Session 1: mount file-backed, write sector 0, unmount (flush + close).
                PcAt286Machine m1 = new PcAt286Machine();
                Assert.That(m1.MountHardDiskFile(0, tmp), Is.True, "file-backed mount failed");
                m1.StorageManager.WriteBlock(ControllerId, 0, 0, pattern);
                Assert.That(m1.StorageManager.Unmount(ControllerId, 0), Is.True, "unmount failed");

                // The bytes must be in the FILE now (not just in RAM).
                byte[] fileHead = new byte[512];
                using (FileStream fs = File.OpenRead(tmp)) { fs.ReadExactly(fileHead, 0, 512); }
                Assert.That(fileHead, Is.EqualTo(pattern), "sector 0 was not written through to the file");

                // Session 2: a fresh machine re-mounts the same file and reads sector 0 back.
                PcAt286Machine m2 = new PcAt286Machine();
                Assert.That(m2.MountHardDiskFile(0, tmp), Is.True);
                byte[] read = m2.StorageManager.ReadBlock(ControllerId, 0, 0, 512);
                m2.StorageManager.Unmount(ControllerId, 0);
                Assert.That(read, Is.EqualTo(pattern), "re-mounted disk did not see the persisted sector");
            }
            finally
            {
                try { File.Delete(tmp); } catch (IOException) { }
            }
        }

        // Changed 2026-11-03 by Ronny's decision ("no image file ever changes size"). Until then this test was
        // MountHardDiskFile_extends_image_to_type_size_and_sets_cmos and required the file to grow to type 1.
        [Test]
        public void MountHardDiskFile_keeps_the_file_size_and_sets_cmos()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "pcat-ext-" + System.Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(tmp, new byte[10 * 1024 * 1024]);   // 20480 sectors — under type 1

            try
            {
                PcAt286Machine m = new PcAt286Machine();
                Assert.That(m.MountHardDiskFile(0, tmp), Is.True);
                m.StorageManager.Unmount(ControllerId, 0);

                // The drive is type 1 (306*4*17 = 20808 sectors); the file keeps its 20480 sectors, and the
                // 328 sectors it does not hold read as zeros and refuse writes.
                Assert.That(new FileInfo(tmp).Length, Is.EqualTo(10L * 1024 * 1024), "the file must keep its size");
                Assert.That((m.Rtc.ReadRegisterDirect(0x12) >> 4) & 0x0F, Is.EqualTo(1), "CMOS 0x12 not set to type 1");
            }
            finally
            {
                try { File.Delete(tmp); } catch (IOException) { }
            }
        }
    }
}
