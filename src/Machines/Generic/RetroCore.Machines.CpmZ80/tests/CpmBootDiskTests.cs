//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.CpmZ80.Tests
{
    /// <summary>
    /// Verifies that the programmatic cpuville CP/M Disk0 image lays out
    /// bytes the same way the physical <c>putsys</c> + <c>cpm_loader</c>
    /// tools produce on a real board, so the machine's <c>cpm</c> monitor
    /// command boots straight from a synthesised image.
    /// </summary>
    [TestFixture]
    public class CpmBootDiskTests
    {
        /// <summary>The boot loader file (<c>cpm_loader.bin</c>) from the machine's ROMs folder.</summary>
        private byte[] _cpmLoader = System.Array.Empty<byte>();

        /// <summary>The CP/M system file (<c>cpm22.sys</c>) from the machine's ROMs folder.</summary>
        private byte[] _cpmSystem = System.Array.Empty<byte>();

        /// <summary>
        /// The package holds no bytes of the loader or of CP/M: reads both files through the ROM
        /// lookup, and fails the tests of this fixture with the standard text (which file, which
        /// folders were searched) when one of them, or the monitor ROM, is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            TestRoms.Require(typeof(CpmZ80Machine));
            _cpmLoader = TestRoms.Bytes(typeof(CpmZ80Machine), CpmZ80Machine.CpmLoaderSlot);
            _cpmSystem = TestRoms.Bytes(typeof(CpmZ80Machine), CpmZ80Machine.CpmSystemSlot);
        }

        [Test]
        public void BuildDisk0_HasCorrectSize()
        {
            byte[] image = CpmBootDisk.BuildDisk0();
            Assert.That(image.Length, Is.EqualTo(CpmBootDisk.DiskSize));
            Assert.That(image.Length, Is.EqualTo(539_136), "78 tracks × 27 sectors × 256 bytes.");
        }

        [Test]
        public void BuildDisk0_FirstSectorContainsLoader()
        {
            byte[] image = CpmBootDisk.BuildDisk0();
            for (int i = 0; i < System.Math.Min(_cpmLoader.Length, CpmBootDisk.LogicalRecordSize); i++)
            {
                Assert.That(image[i], Is.EqualTo(_cpmLoader[i]), $"Loader byte {i} must match cpm_loader[{i}].");
            }
        }

        [Test]
        public void BuildDisk0_SystemImageStartsAtTrack0Sector2()
        {
            byte[] image = CpmBootDisk.BuildDisk0();
            int offset = CpmBootDisk.SectorOffset(track: 0, sector: 2);
            Assert.That(offset, Is.EqualTo(512), "Track 0 sector 2 at byte offset 512.");
            for (int i = 0; i < 16; i++)
            {
                Assert.That(image[offset + i], Is.EqualTo(_cpmSystem[i]), $"System byte {i} should match cpm22sys[{i}].");
            }
        }

        [Test]
        public void BuildDisk0_WrapsFromTrack0ToTrack1_AfterSector26()
        {
            byte[] image = CpmBootDisk.BuildDisk0();

            // Last byte written on track 0 goes into sector 26, offset 127 (end of first 128-byte record).
            int track0LastSrc = 25 * CpmBootDisk.LogicalRecordSize - 1;
            int track0LastDst = CpmBootDisk.SectorOffset(0, 26) + CpmBootDisk.LogicalRecordSize - 1;
            if (track0LastSrc < _cpmSystem.Length)
            {
                Assert.That(image[track0LastDst], Is.EqualTo(_cpmSystem[track0LastSrc]), "Last byte of track 0 segment.");
            }

            // First byte on track 1 sector 1 continues the system image.
            int track1FirstSrc = 25 * CpmBootDisk.LogicalRecordSize;
            int track1FirstDst = CpmBootDisk.SectorOffset(1, 1);
            if (track1FirstSrc < _cpmSystem.Length)
            {
                Assert.That(image[track1FirstDst], Is.EqualTo(_cpmSystem[track1FirstSrc]), "First byte of track 1 segment.");
            }
        }

        /// <summary>
        /// The disk that --install-cpm makes starts CP/M from the monitor, has an empty directory, and takes a
        /// file that is there again after a second start.
        /// </summary>
        [Test]
        public void InstalledDisk_StartsCpm_AndKeepsAFile()
        {
            string folder = Path.Combine(Path.GetTempPath(), "cpmz80-boot-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string disk = Path.Combine(folder, "Disk0.dsk");
                File.WriteAllBytes(disk, new byte[CpmBootDisk.DiskSize]);

                string first = Session(disk, "cpm\r", "dir\r", "save 1 x.com\r", "dir\r");
                string second = Session(disk, "cpm\r", "dir\r");

                Assert.That(first, Does.Contain("A>dir\r\r\nNo file"), "the prompt and an empty directory");
                Assert.That(first, Does.Contain("A: X        COM"), "the saved file");
                Assert.That(second, Does.Contain("A: X        COM"), "the saved file after a new start");
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // A new machine with the disk in drive 0: types each line, and gives everything the console showed.
        private static string Session(string disk, params string[] lines)
        {
            const int instructionsAfterEachLine = 400_000;
            CpmZ80Machine machine = new CpmZ80Machine();
            StringBuilder shown = new StringBuilder();
            machine.PrimaryConsole.OnByteOutput += value => shown.Append((char)value);
            machine.ConfigureFromArgs(new[] { "--install-cpm", "--disk", "0=" + disk });
            machine.Reset();
            machine.Run(instructionsAfterEachLine);
            for (int line = 0; line < lines.Length; line++)
            {
                for (int i = 0; i < lines[line].Length; i++)
                {
                    machine.PrimaryConsole.TryWriteByte((byte)lines[line][i]);
                }

                machine.Run(instructionsAfterEachLine);
            }

            Assert.That(machine.StorageManager.Unmount("disk0", 0), Is.True, "the disk is taken out, so its file is closed");
            return shown.ToString();
        }

        [Test]
        public void IsBlank_DetectsUninitializedAndPopulatedDisks()
        {
            byte[] blank = new byte[CpmBootDisk.DiskSize];
            Assert.That(CpmBootDisk.IsBlank(blank), Is.True);

            byte[] populated = CpmBootDisk.BuildDisk0();
            Assert.That(CpmBootDisk.IsBlank(populated), Is.False);
        }

        [Test]
        public void ConfigureFromArgs_InstallCpm_SeedsBlankFile()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "cpmz80-seed-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string diskPath = Path.Combine(tempDir, "Disk0.dsk");
                File.WriteAllBytes(diskPath, new byte[CpmBootDisk.DiskSize]);

                CpmZ80Machine machine = new CpmZ80Machine();
                machine.ConfigureFromArgs(new[] { "--install-cpm", "--disk", "0=" + diskPath });

                byte[] contents;
                using (FileStream fs = new FileStream(diskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    contents = new byte[fs.Length];
                    fs.ReadExactly(contents);
                }
                Assert.That(CpmBootDisk.IsBlank(contents), Is.False, "--install-cpm should have seeded the image.");
                Assert.That(contents[0], Is.EqualTo(_cpmLoader[0]), "First byte is the boot loader.");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* best-effort */ }
            }
        }
    }
}
