//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Verifies that disk media flows through the MachineBase block-device manager
    /// (StorageManager) rather than a chip-owned temp file. A successful
    /// <see cref="PcXtMachine.MountFloppy"/> proves the uPD765 was wired as a
    /// controller (AddController → WireStorageCallbacks) and bound to the manager,
    /// because MountStorageBackedDrive returns false when the callbacks are absent.
    /// </summary>
    [TestFixture]
    public class StorageManagerTests
    {
        [Test]
        public void Floppy_mounts_through_the_block_device_manager()
        {
            PcXtMachine machine = new PcXtMachine();

            // A blank 1.44 MB image (80 cyl × 2 heads × 18 sectors × 512).
            Assert.That(machine.MountFloppy(0, new byte[1474560], "blank144.img"), Is.True,
                "MountFloppy should mount via StorageManager and bind the block-backed drive");
            Assert.That(machine.Fdc.IsDriveReady(0), Is.True, "drive A: should report ready after a block-backed mount");
            Assert.That(machine.IsMounted("floppy", 0), Is.True, "the floppy slot should report unit 0 mounted");
        }

        [Test]
        public void Floppy_360k_image_binds_a_block_backed_drive()
        {
            PcXtMachine machine = new PcXtMachine();
            // 360 KB (40 × 2 × 9 × 512) — geometry auto-detected from size.
            Assert.That(machine.MountFloppy(0, new byte[368640], "blank360.img"), Is.True);
            Assert.That(machine.Fdc.IsDriveReady(0), Is.True);
        }

        [Test]
        public void Empty_or_oversize_drive_index_is_rejected()
        {
            PcXtMachine machine = new PcXtMachine();
            Assert.That(machine.MountFloppy(0, System.Array.Empty<byte>(), "empty.img"), Is.False);
            Assert.That(machine.MountFloppy(4, new byte[368640], "baddrive.img"), Is.False);
        }

        [Test]
        public void Hard_disk_mounts_through_the_block_device_manager()
        {
            PcXtMachine machine = new PcXtMachine();

            // A blank 10 MB XT-IDE hard-disk image.
            byte[] img = new byte[10 * 1024 * 1024];
            Assert.That(machine.MountHardDisk(0, img, "blank10mb.img"), Is.True,
                "MountHardDisk should attach the drive to the channel and mount via StorageManager");
            Assert.That(machine.IsMounted("hdd", 0), Is.True, "the hdd slot should report unit 0 mounted");
        }

        [Test]
        public void Hard_disk_block_round_trips_through_the_storage_manager()
        {
            PcXtMachine machine = new PcXtMachine();

            byte[] img = new byte[10 * 1024 * 1024];
            Assert.That(machine.MountHardDisk(0, img, "blank10mb.img"), Is.True);

            // Write a pattern through the StorageManager and read it back — this proves
            // AddController bound the AtaHardDisk's block callbacks to the manager.
            byte[] pattern = { 0xDE, 0xAD, 0xBE, 0xEF, 0x12, 0x34, 0x56, 0x78 };
            machine.StorageManager!.WriteBlock("xt-ide0", 0, 0, pattern);
            byte[] back = machine.StorageManager!.ReadBlock("xt-ide0", 0, 0, pattern.Length);

            Assert.That(back, Is.EqualTo(pattern), "the block read back must match what was written");
        }

        [Test]
        public void File_backed_hard_disk_persists_writes_across_a_remount()
        {
            // Reproduces the FDISK-survives-reset-but-not-restart report: a file-backed
            // mount (MountHardDiskFile) must flush guest writes to the file so they
            // survive disposing the machine and re-mounting the SAME file in a fresh one.
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rc-xtide-persist-" + System.Guid.NewGuid().ToString("N") + ".img");
            try
            {
                // Blank 10 MB image on disk (a whole number of 512-byte sectors).
                using (System.IO.FileStream fs = System.IO.File.Create(path))
                {
                    fs.SetLength(10L * 1024 * 1024);
                }

                // Mount #1 — write a recognisable pattern at the partition-table sector.
                byte[] pattern = { 0x55, 0xAA, 0xC0, 0xFF, 0xEE, 0x01, 0x02, 0x03 };
                {
                    PcXtMachine first = new PcXtMachine();
                    Assert.That(first.MountHardDiskFile(0, path), Is.True, "file-backed mount should succeed");
                    Assert.That(first.IsMounted("hdd", 0), Is.True);
                    first.StorageManager!.WriteBlock("xt-ide0", 0, 0, pattern);
                    // Drop all mounts so the file handle is released before the remount.
                    first.StorageManager!.Unmount("xt-ide0", 0);
                }

                // Mount #2 — a brand-new machine re-opens the SAME file; the pattern
                // written by the first machine must still be there (true persistence).
                {
                    PcXtMachine second = new PcXtMachine();
                    Assert.That(second.MountHardDiskFile(0, path), Is.True, "re-mount of the same file should succeed");
                    byte[] back = second.StorageManager!.ReadBlock("xt-ide0", 0, 0, pattern.Length);
                    Assert.That(back, Is.EqualTo(pattern), "writes from the first session must persist to the file");
                    second.StorageManager!.Unmount("xt-ide0", 0);
                }
            }
            finally
            {
                try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { /* best-effort cleanup */ }
            }
        }
    }
}
