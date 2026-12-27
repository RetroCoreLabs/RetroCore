//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Devices.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Validation of the HLE disk drive and its disk sources: CBM <c>.d64</c>/<c>.d71</c>
    /// directory parsing + file read, host-folder listing, the <c>LOAD"$"</c>
    /// directory-program generation, the CP/M directory reader, and the drive's
    /// channel API.
    /// </summary>
    [TestFixture]
    public class IecDriveTests
    {
        // ── Synthetic CBM image helpers ──

        private static int SectorsPerTrack(int track)
        {
            int t = track > 35 ? track - 35 : track;
            if (t <= 17) return 21;
            if (t <= 24) return 19;
            if (t <= 30) return 18;
            return 17;
        }

        private static int Offset(int track, int sector)
        {
            int before = 0;
            for (int t = 1; t < track; t++) before += SectorsPerTrack(t);
            return (before + sector) * 256;
        }

        // Build a minimal CBM image: a disk name, one PRG entry, and the file data.
        private static byte[] BuildImage(int sizeBytes, string diskName, string fileName, byte[] fileData)
        {
            byte[] d = new byte[sizeBytes];

            int bam = Offset(18, 0);
            d[bam + 0] = 18; // first directory sector track
            d[bam + 1] = 1;  // first directory sector sector
            for (int i = 0; i < 16; i++)
            {
                d[bam + 0x90 + i] = i < diskName.Length ? (byte)diskName[i] : (byte)0xA0;
            }
            d[bam + 0xA2] = (byte)'0';
            d[bam + 0xA3] = (byte)'1';
            d[bam + 0xA5] = (byte)'2';
            d[bam + 0xA6] = (byte)'A';
            // Some free blocks in the BAM (side-1 free-count bytes).
            for (int t = 1; t <= 35; t++)
            {
                if (t != 18) d[bam + 4 + (t - 1) * 4] = 10;
            }

            // Directory sector 18/1 — last in chain.
            int dir = Offset(18, 1);
            d[dir + 0] = 0; // no next dir sector
            d[dir + 1] = 0;
            int e = dir; // entry 0
            d[e + 2] = 0x82; // closed PRG
            d[e + 3] = 17;   // first data track
            d[e + 4] = 0;    // first data sector
            for (int i = 0; i < 16; i++)
            {
                d[e + 5 + i] = i < fileName.Length ? (byte)fileName[i] : (byte)0xA0;
            }
            d[e + 30] = 1; // blocks lo
            d[e + 31] = 0; // blocks hi

            // File data chain at 17/0 — single last sector.
            int data = Offset(17, 0);
            d[data + 0] = 0;                      // last sector
            d[data + 1] = (byte)(1 + fileData.Length); // index of last used byte
            for (int i = 0; i < fileData.Length; i++)
            {
                d[data + 2 + i] = fileData[i];
            }

            return d;
        }

        // ── CBM image directory ──

        /// <summary>A .d64 lists its directory entries with name, type and block count.</summary>
        [Test]
        public void D64_Directory_ListsEntries()
        {
            byte[] data = new byte[] { 1, 2, 3, 4 };
            CbmDiskImage img = new CbmDiskImage(BuildImage(174848, "MY DISK", "HELLO", data));

            Assert.That(img.DiskName, Is.EqualTo("MY DISK"));
            Assert.That(img.DosType, Is.EqualTo("2A"));

            IReadOnlyList<CbmFileEntry> dir = img.Directory();
            Assert.That(dir, Has.Count.EqualTo(1));
            Assert.That(dir[0].Name, Is.EqualTo("HELLO"));
            Assert.That(dir[0].Type, Is.EqualTo(CbmFileType.PRG));
            Assert.That(dir[0].Blocks, Is.EqualTo(1));
        }

        /// <summary>A .d64 reads a file's bytes by following its sector chain.</summary>
        [Test]
        public void D64_ReadFile_ReturnsBytes()
        {
            byte[] data = new byte[] { 0x01, 0x08, 0xDE, 0xAD, 0xBE, 0xEF };
            CbmDiskImage img = new CbmDiskImage(BuildImage(174848, "MY DISK", "HELLO", data));
            byte[]? read = img.ReadFile("HELLO");
            Assert.That(read, Is.EqualTo(data));
        }

        /// <summary>A wildcard pattern matches a directory entry.</summary>
        [Test]
        public void D64_ReadFile_WildcardMatches()
        {
            byte[] data = new byte[] { 9, 9 };
            CbmDiskImage img = new CbmDiskImage(BuildImage(174848, "DISK", "HELLO", data));
            Assert.That(img.ReadFile("HE*"), Is.EqualTo(data));
        }

        /// <summary>A 70-track .d71 image is recognised as double-sided.</summary>
        [Test]
        public void D71_IsDoubleSided()
        {
            byte[] data = new byte[] { 7 };
            CbmDiskImage img = new CbmDiskImage(BuildImage(349696, "D71 DISK", "PROG", data));
            Assert.That(img.IsDoubleSided, Is.True);
            Assert.That(img.Directory(), Has.Count.EqualTo(1));
        }

        /// <summary>An unrecognised image size is rejected.</summary>
        [Test]
        public void CbmImage_BadSize_Throws()
        {
            Assert.That(() => new CbmDiskImage(new byte[1000]), Throws.ArgumentException);
        }

        // ── 1581 (.d81) image ──

        // Byte offset of a track/sector in a .d81 (constant 40 sectors/track).
        private static int OffsetD81(int track, int sector)
        {
            return ((track - 1) * 40 + sector) * 256;
        }

        // Build a minimal valid 1581 image: header (40/0), two BAM sectors with
        // free counts, one PRG directory entry (40/3) and a single-sector file (1/0).
        private static byte[] BuildD81(string diskName, string fileName, byte[] fileData)
        {
            byte[] d = new byte[819200];

            // Header sector 40/0.
            int hdr = OffsetD81(40, 0);
            d[hdr + 0] = 40; // first directory sector track
            d[hdr + 1] = 3;  // first directory sector sector
            d[hdr + 2] = (byte)'D';
            for (int i = 0; i < 16; i++)
            {
                d[hdr + 0x04 + i] = i < diskName.Length ? (byte)diskName[i] : (byte)0xA0;
            }
            d[hdr + 0x16] = (byte)'0';
            d[hdr + 0x17] = (byte)'1';
            d[hdr + 0x19] = (byte)'3';
            d[hdr + 0x1A] = (byte)'D';

            // BAM 40/1 (tracks 1-40) and 40/2 (tracks 41-80): 6-byte entries from
            // offset $10, first byte = free-sector count. 40 free on every track.
            int bam1 = OffsetD81(40, 1);
            int bam2 = OffsetD81(40, 2);
            for (int t = 1; t <= 40; t++)
            {
                d[bam1 + 0x10 + (t - 1) * 6] = 40;
            }
            for (int t = 41; t <= 80; t++)
            {
                d[bam2 + 0x10 + (t - 41) * 6] = 40;
            }

            // Directory sector 40/3 — last in chain, one PRG entry.
            int dir = OffsetD81(40, 3);
            d[dir + 0] = 0; // no next dir sector
            d[dir + 1] = 0;
            d[dir + 2] = 0x82; // closed PRG
            d[dir + 3] = 1;    // first data track
            d[dir + 4] = 0;    // first data sector
            for (int i = 0; i < 16; i++)
            {
                d[dir + 5 + i] = i < fileName.Length ? (byte)fileName[i] : (byte)0xA0;
            }
            d[dir + 30] = 1; // blocks lo
            d[dir + 31] = 0; // blocks hi

            // File data chain at 1/0 — single last sector.
            int data = OffsetD81(1, 0);
            d[data + 0] = 0;                           // last sector
            d[data + 1] = (byte)(1 + fileData.Length); // index of last used byte
            for (int i = 0; i < fileData.Length; i++)
            {
                d[data + 2 + i] = fileData[i];
            }

            return d;
        }

        /// <summary>A .d81 lists its directory header fields and PRG entry.</summary>
        [Test]
        public void D81_Directory_ListsEntries()
        {
            byte[] data = new byte[] { 1, 2, 3, 4 };
            D81DiskImage img = new D81DiskImage(BuildD81("1581 DISK", "HELLO", data));

            Assert.That(img.DiskName, Is.EqualTo("1581 DISK"));
            Assert.That(img.DiskId, Is.EqualTo("01"));
            Assert.That(img.DosType, Is.EqualTo("3D"));

            IReadOnlyList<CbmFileEntry> dir = img.Directory();
            Assert.That(dir, Has.Count.EqualTo(1));
            Assert.That(dir[0].Name, Is.EqualTo("HELLO"));
            Assert.That(dir[0].Type, Is.EqualTo(CbmFileType.PRG));
            Assert.That(dir[0].Blocks, Is.EqualTo(1));
        }

        /// <summary>A .d81 reads a file's bytes by following its sector chain.</summary>
        [Test]
        public void D81_ReadFile_ReturnsBytes()
        {
            byte[] data = new byte[] { 0x01, 0x08, 0xDE, 0xAD, 0xBE, 0xEF };
            D81DiskImage img = new D81DiskImage(BuildD81("1581 DISK", "HELLO", data));
            Assert.That(img.ReadFile("HE*"), Is.EqualTo(data));
        }

        /// <summary>A blank 1581 reports the directory track as wholly unavailable.</summary>
        [Test]
        public void D81_BlocksFree_ExcludesDirectoryTrack()
        {
            // Every non-directory track (79 of them) shows 40 free sectors.
            D81DiskImage img = new D81DiskImage(BuildD81("DISK", "F", new byte[] { 1 }));
            Assert.That(img.BlocksFree, Is.EqualTo(79 * 40));
        }

        /// <summary>An image with the trailing error map is recognised.</summary>
        [Test]
        public void D81_WithErrorInfo_IsAccepted()
        {
            byte[] image = new byte[819200 + 80 * 40];
            D81DiskImage img = new D81DiskImage(image);
            Assert.That(img.HasErrorInfo, Is.True);
        }

        /// <summary>An unrecognised .d81 size is rejected.</summary>
        [Test]
        public void D81_BadSize_Throws()
        {
            Assert.That(() => new D81DiskImage(new byte[1000]), Throws.ArgumentException);
        }

        // ── Writable images (SAVE) ──

        // A blank, fully-free 35-track .d64: all sectors free on tracks 1-35 (track 18
        // excluded), an empty directory sector at 18/1, and valid header fields.
        private static byte[] BuildBlankD64()
        {
            byte[] d = new byte[174848];
            int bam = Offset(18, 0);
            for (int i = 0; i < 16; i++)
            {
                d[bam + 0x90 + i] = 0xA0;
            }
            d[bam + 0xA2] = (byte)'0';
            d[bam + 0xA3] = (byte)'0';
            d[bam + 0xA5] = (byte)'2';
            d[bam + 0xA6] = (byte)'A';

            for (int t = 1; t <= 35; t++)
            {
                int entry = bam + 4 + (t - 1) * 4;
                if (t == 18)
                {
                    continue; // directory track left as 0 free (allocator skips it)
                }
                int spt = SectorsPerTrack(t);
                d[entry] = (byte)spt;
                for (int s = 0; s < spt; s++)
                {
                    d[entry + 1 + (s >> 3)] |= (byte)(1 << (s & 7));
                }
            }

            int dir = Offset(18, 1);
            d[dir + 0] = 0;     // last directory sector
            d[dir + 1] = 0xFF;  // all 8 slots empty
            return d;
        }

        /// <summary>A folder-as-disk SAVE writes a .prg that lists and reads back.</summary>
        [Test]
        public void Folder_WriteFile_RoundTrips()
        {
            string dir = Path.Combine(Path.GetTempPath(), "iec_save_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                FolderDiskImage img = new FolderDiskImage(dir);
                byte[] file = { 0x01, 0x08, 0xDE, 0xAD, 0xBE, 0xEF };
                Assert.That(img.WriteFile("HELLO", file), Is.True);
                Assert.That(File.Exists(Path.Combine(dir, "HELLO.prg")), Is.True);
                Assert.That(img.ReadFile("HELLO"), Is.EqualTo(file));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>A .d64 SAVE allocates a block, lists the file and reads its bytes back.</summary>
        [Test]
        public void D64_WriteFile_RoundTrips()
        {
            CbmDiskImage img = new CbmDiskImage(BuildBlankD64());
            int before = img.BlocksFree;
            byte[] file = { 0x01, 0x08, 0x11, 0x22, 0x33 };

            Assert.That(img.WriteFile("HELLO", file), Is.True);
            IReadOnlyList<CbmFileEntry> dir = img.Directory();
            Assert.That(dir, Has.Count.EqualTo(1));
            Assert.That(dir[0].Name, Is.EqualTo("HELLO"));
            Assert.That(dir[0].Type, Is.EqualTo(CbmFileType.PRG));
            Assert.That(img.ReadFile("HELLO"), Is.EqualTo(file));
            Assert.That(img.BlocksFree, Is.EqualTo(before - 1), "one block consumed");
        }

        /// <summary>A multi-sector .d64 SAVE chains blocks and reads back byte-exact.</summary>
        [Test]
        public void D64_WriteFile_MultiSector_RoundTrips()
        {
            CbmDiskImage img = new CbmDiskImage(BuildBlankD64());
            int before = img.BlocksFree;
            byte[] file = new byte[600]; // 600 bytes → 3 blocks (254 each)
            for (int i = 0; i < file.Length; i++)
            {
                file[i] = (byte)(i * 7 + 1);
            }

            Assert.That(img.WriteFile("BIG", file), Is.True);
            Assert.That(img.ReadFile("BIG"), Is.EqualTo(file));
            Assert.That(img.BlocksFree, Is.EqualTo(before - 3), "three blocks consumed");
        }

        /// <summary>Re-SAVE of the same name replaces the file and reclaims the old blocks.</summary>
        [Test]
        public void D64_WriteFile_Overwrite_ReplacesAndReclaims()
        {
            CbmDiskImage img = new CbmDiskImage(BuildBlankD64());
            img.WriteFile("PROG", new byte[] { 0x01, 0x08, 1, 2, 3 });
            int afterFirst = img.BlocksFree;

            byte[] second = { 0x01, 0x08, 9, 9 };
            Assert.That(img.WriteFile("PROG", second), Is.True);
            Assert.That(img.Directory(), Has.Count.EqualTo(1), "still one entry");
            Assert.That(img.ReadFile("PROG"), Is.EqualTo(second));
            Assert.That(img.BlocksFree, Is.EqualTo(afterFirst), "old block reclaimed, new one taken");
        }

        /// <summary>A full .d64 declines the write.</summary>
        [Test]
        public void D64_WriteFile_DiskFull_ReturnsFalse()
        {
            byte[] data = BuildBlankD64();
            // Zero every track's free count → no allocatable sector.
            int bam = Offset(18, 0);
            for (int t = 1; t <= 35; t++)
            {
                data[bam + 4 + (t - 1) * 4] = 0;
            }
            CbmDiskImage img = new CbmDiskImage(data);
            Assert.That(img.WriteFile("X", new byte[] { 1, 2, 3 }), Is.False);
        }

        /// <summary>A .d64 SAVE persists the mutated image back to its backing file.</summary>
        [Test]
        public void D64_WriteFile_PersistsToBackingFile()
        {
            string path = Path.Combine(Path.GetTempPath(), "iec_d64_" + Path.GetRandomFileName() + ".d64");
            File.WriteAllBytes(path, BuildBlankD64());
            try
            {
                CbmDiskImage img = new CbmDiskImage(File.ReadAllBytes(path), path);
                img.WriteFile("SAVED", new byte[] { 0x01, 0x08, 0x42 });

                // A fresh image read from the file sees the saved program.
                CbmDiskImage reloaded = new CbmDiskImage(File.ReadAllBytes(path));
                Assert.That(reloaded.ReadFile("SAVED"), Is.EqualTo(new byte[] { 0x01, 0x08, 0x42 }));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A disk image file marked read-only on the host is a write protected disk for the
        /// built-in drive: SAVE is refused, an open for writing gives status 26, and neither
        /// the disk in memory nor the file changes. Before 2026-12-27 the SAVE was taken into
        /// memory, could not be written to the file, and was lost without a word (the
        /// <c>.d64</c> case was mended first, the <c>.d81</c> case with this test).
        /// </summary>
        /// <param name="extension">The kind of image file.</param>
        [TestCase(".d64")]
        [TestCase(".d81")]
        public void Save_ToAnImageFileMarkedReadOnlyOnTheHost_IsRefusedWithStatus26(string extension)
        {
            byte[] blank = extension == ".d81" ? BuildBlankD81() : BlankCbmDisk.Build35();
            string path = Path.Combine(Path.GetTempPath(), "rodisk_" + Path.GetRandomFileName() + extension);
            File.WriteAllBytes(path, blank);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                IECDiskDrive drive = new IECDiskDrive(8);
                drive.Mount(path);

                Assert.That(drive.RefusesWrites, Is.True, "a file marked read-only is a write protected disk");
                Assert.That(drive.SaveFile("ONE", new byte[] { 0x01, 0x08, 0x11 }), Is.False, "SAVE is refused");
                Assert.That(drive.Open(1, "TWO"), Is.False, "an open for writing is refused");
                Assert.That(drive.Status, Does.StartWith("26,"), "the status line of a write protected disk");
                Assert.That(drive.GetFile("ONE"), Is.Null, "nothing was written to the disk in memory");
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(blank), "the file on the host is as it was");
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        // A blank 1581 image: header (40/0 → first dir 40/3), both BAM sectors all-free
        // (40 sectors/track, 5-byte bitmaps), empty directory at 40/3.
        private static byte[] BuildBlankD81()
        {
            byte[] d = new byte[819200];
            int hdr = OffsetD81(40, 0);
            d[hdr + 0] = 40;
            d[hdr + 1] = 3;
            d[hdr + 2] = (byte)'D';
            for (int i = 0; i < 16; i++)
            {
                d[hdr + 0x04 + i] = 0xA0;
            }
            d[hdr + 0x16] = (byte)'0';
            d[hdr + 0x17] = (byte)'0';
            d[hdr + 0x19] = (byte)'3';
            d[hdr + 0x1A] = (byte)'D';

            int bam1 = OffsetD81(40, 1);
            int bam2 = OffsetD81(40, 2);
            for (int t = 1; t <= 80; t++)
            {
                int entry = t <= 40 ? bam1 + 0x10 + (t - 1) * 6 : bam2 + 0x10 + (t - 41) * 6;
                if (t == 40)
                {
                    continue; // directory track left 0-free (allocator skips it)
                }
                d[entry] = 40;
                d[entry + 1] = 0xFF;
                d[entry + 2] = 0xFF;
                d[entry + 3] = 0xFF;
                d[entry + 4] = 0xFF;
                d[entry + 5] = 0xFF; // 40 bits = 5 bytes exactly
            }

            int dir = OffsetD81(40, 3);
            d[dir + 0] = 0;
            d[dir + 1] = 0xFF;
            return d;
        }

        /// <summary>A .d81 SAVE allocates, lists and reads back byte-exact.</summary>
        [Test]
        public void D81_WriteFile_RoundTrips()
        {
            D81DiskImage img = new D81DiskImage(BuildBlankD81());
            byte[] file = { 0x01, 0x08, 0xAB, 0xCD, 0xEF };
            Assert.That(img.WriteFile("NEWFILE", file), Is.True);

            IReadOnlyList<CbmFileEntry> dir = img.Directory();
            Assert.That(dir, Has.Count.EqualTo(1));
            Assert.That(dir[0].Name, Is.EqualTo("NEWFILE"));
            Assert.That(img.ReadFile("NEWFILE"), Is.EqualTo(file));
        }

        // ── Folder source ──

        /// <summary>A host folder is listed as a disk of PRG entries.</summary>
        [Test]
        public void Folder_ListsFilesAsEntries()
        {
            string dir = Path.Combine(Path.GetTempPath(), "iec_folder_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllBytes(Path.Combine(dir, "game.prg"), new byte[300]);
                File.WriteAllBytes(Path.Combine(dir, "data.bin"), new byte[100]);

                FolderDiskImage img = new FolderDiskImage(dir);
                IReadOnlyList<CbmFileEntry> entries = img.Directory();

                Assert.That(entries, Has.Count.EqualTo(2));
                Assert.That(entries[0].Name, Is.EqualTo("DATA.BIN"));
                Assert.That(entries[1].Name, Is.EqualTo("GAME"), ".prg extension stripped");
                Assert.That(entries[1].Blocks, Is.EqualTo(2), "300 bytes → 2 blocks");
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>A file loads straight from a host folder.</summary>
        [Test]
        public void Folder_ReadFile_ReturnsBytes()
        {
            string dir = Path.Combine(Path.GetTempPath(), "iec_folder_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                byte[] payload = { 1, 2, 3, 4, 5 };
                File.WriteAllBytes(Path.Combine(dir, "boot.prg"), payload);
                FolderDiskImage img = new FolderDiskImage(dir);
                Assert.That(img.ReadFile("BOOT"), Is.EqualTo(payload));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// A <c>.prg</c> file resolves both by its bare directory name and with the
        /// <c>.prg</c> suffix (LOAD"PROG" and LOAD"PROG.PRG" both work).
        /// </summary>
        [Test]
        public void Folder_ReadFile_AcceptsNameWithOrWithoutPrgExtension()
        {
            string dir = Path.Combine(Path.GetTempPath(), "iec_folder_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                byte[] payload = { 9, 8, 7 };
                File.WriteAllBytes(Path.Combine(dir, "prog.prg"), payload);
                FolderDiskImage img = new FolderDiskImage(dir);

                Assert.Multiple(() =>
                {
                    Assert.That(img.ReadFile("PROG"), Is.EqualTo(payload), "bare name");
                    Assert.That(img.ReadFile("PROG.PRG"), Is.EqualTo(payload), "with .prg suffix");
                    Assert.That(img.ReadFile("prog.prg"), Is.EqualTo(payload), "lower-case suffix");
                });
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        // Build a PC64 single-file container: "C64File\0" + 16-byte name + record
        // size + reserved byte, then the file data.
        private static byte[] BuildP00(string cbmName, byte[] data)
        {
            byte[] sig = { 0x43, 0x36, 0x34, 0x46, 0x69, 0x6C, 0x65, 0x00 }; // "C64File\0"
            byte[] container = new byte[26 + data.Length];
            System.Array.Copy(sig, container, sig.Length);
            for (int i = 0; i < cbmName.Length && i < 16; i++)
            {
                container[8 + i] = (byte)cbmName[i];
            }
            // bytes 24,25 = record size + reserved, left 0.
            System.Array.Copy(data, 0, container, 26, data.Length);
            return container;
        }

        /// <summary>
        /// A PC64 <c>.P00</c> container is listed under its embedded CBM name and
        /// type, and reads back with the 26-byte header stripped (so a PRG loads like
        /// a plain <c>.prg</c>).
        /// </summary>
        [Test]
        public void Folder_Pc64Container_ListsEmbeddedNameAndStripsHeader()
        {
            string dir = Path.Combine(Path.GetTempPath(), "iec_folder_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                // PRG payload: $0801 load address + two bytes.
                byte[] payload = { 0x01, 0x08, 0xAA, 0xBB };
                File.WriteAllBytes(Path.Combine(dir, "anything.p00"), BuildP00("DEMO", payload));

                FolderDiskImage img = new FolderDiskImage(dir);

                IReadOnlyList<CbmFileEntry> dirList = img.Directory();
                Assert.That(dirList, Has.Count.EqualTo(1));
                Assert.Multiple(() =>
                {
                    // Listed under the EMBEDDED name, not the host filename "anything".
                    Assert.That(dirList[0].Name, Is.EqualTo("DEMO"));
                    Assert.That(dirList[0].Type, Is.EqualTo(CbmFileType.PRG));

                    // Read strips the header → the raw PRG bytes.
                    Assert.That(img.ReadFile("DEMO"), Is.EqualTo(payload));
                });
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        /// <summary>A <c>.S00</c> container lists as a SEQ file (the extension letter sets the type).</summary>
        [Test]
        public void Folder_Pc64Container_SeqExtensionListsAsSeq()
        {
            string dir = Path.Combine(Path.GetTempPath(), "iec_folder_" + Path.GetRandomFileName());
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllBytes(Path.Combine(dir, "notes.s00"), BuildP00("NOTES", new byte[] { 1, 2, 3 }));
                FolderDiskImage img = new FolderDiskImage(dir);

                IReadOnlyList<CbmFileEntry> dirList = img.Directory();
                Assert.That(dirList, Has.Count.EqualTo(1));
                Assert.That(dirList[0].Type, Is.EqualTo(CbmFileType.SEQ));
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        // ── Directory program ──

        /// <summary>The LOAD"$" program starts at $0401 and carries the name, file and footer.</summary>
        [Test]
        public void DirectoryProgram_HasLoadAddressNameAndEntries()
        {
            CbmDiskImage img = new CbmDiskImage(BuildImage(174848, "MY DISK", "HELLO", new byte[] { 1 }));
            byte[] prog = CbmDirectory.Build(img);

            Assert.That(prog[0], Is.EqualTo(0x01), "load address low $01");
            Assert.That(prog[1], Is.EqualTo(0x04), "load address high $04");

            string text = System.Text.Encoding.ASCII.GetString(prog);
            Assert.That(text, Does.Contain("MY DISK"), "disk name in header");
            Assert.That(text, Does.Contain("HELLO"), "file name listed");
            Assert.That(text, Does.Contain("PRG"), "file type listed");
            Assert.That(text, Does.Contain("BLOCKS FREE."), "footer line");

            // Terminating zero link.
            Assert.That(prog[prog.Length - 1], Is.EqualTo(0x00));
            Assert.That(prog[prog.Length - 2], Is.EqualTo(0x00));
        }

        // ── CP/M directory ──

        /// <summary>The CP/M directory reader lists 8.3 files and sums extent records.</summary>
        [Test]
        public void Cpm_Directory_ListsFiles()
        {
            byte[] dir = new byte[64]; // two 32-byte entries
            // Entry 0: user 0, "PIP     COM", 64 records.
            WriteCpm(dir, 0, user: 0, name: "PIP", ext: "COM", records: 64);
            // Entry 1: empty.
            dir[32] = 0xE5;

            IReadOnlyList<CpmFileEntry> files = CpmDirectory.Parse(dir);
            Assert.That(files, Has.Count.EqualTo(1));
            Assert.That(files[0].Name, Is.EqualTo("PIP.COM"));
            Assert.That(files[0].SizeBytes, Is.EqualTo(64 * 128));
        }

        private static void WriteCpm(byte[] dir, int offset, int user, string name, string ext, int records)
        {
            dir[offset] = (byte)user;
            for (int i = 0; i < 8; i++) dir[offset + 1 + i] = (byte)(i < name.Length ? name[i] : ' ');
            for (int i = 0; i < 3; i++) dir[offset + 9 + i] = (byte)(i < ext.Length ? ext[i] : ' ');
            dir[offset + 15] = (byte)records;
        }

        // ── Drive channel API ──

        /// <summary>Opening "$" streams the directory program byte-for-byte.</summary>
        [Test]
        public void Drive_OpenDollar_StreamsDirectory()
        {
            CbmDiskImage img = new CbmDiskImage(BuildImage(174848, "MY DISK", "HELLO", new byte[] { 1 }));
            IECDiskDrive drive = new IECDiskDrive(8, DriveModel.Vic1541);
            drive.Mount(img);

            byte[] expected = drive.GetDirectoryProgram();
            Assert.That(drive.Open(0, "$"), Is.True);

            List<byte> streamed = new List<byte>();
            int b;
            while ((b = drive.Read(0)) >= 0)
            {
                streamed.Add((byte)b);
            }
            Assert.That(streamed.ToArray(), Is.EqualTo(expected));
            Assert.That(drive.AtEnd(0), Is.True);
        }

        /// <summary>Opening a named file streams its bytes.</summary>
        [Test]
        public void Drive_OpenFile_StreamsBytes()
        {
            byte[] payload = { 0x01, 0x08, 0x11, 0x22 };
            CbmDiskImage img = new CbmDiskImage(BuildImage(174848, "DISK", "HELLO", payload));
            IECDiskDrive drive = new IECDiskDrive(8);
            drive.Mount(img);

            Assert.That(drive.Open(2, "HELLO"), Is.True);
            List<byte> streamed = new List<byte>();
            int b;
            while ((b = drive.Read(2)) >= 0) streamed.Add((byte)b);
            Assert.That(streamed.ToArray(), Is.EqualTo(payload));
        }

        /// <summary>A 1571 drive advertises double-sided support for the C128 CP/M path.</summary>
        [Test]
        public void Drive_1571Model()
        {
            IECDiskDrive drive = new IECDiskDrive(8, DriveModel.Vic1571);
            Assert.That(drive.Model, Is.EqualTo(DriveModel.Vic1571));
            Assert.That(drive.DeviceNumber, Is.EqualTo(8));
        }

        /// <summary>An empty drive yields an empty directory program and no file.</summary>
        [Test]
        public void Drive_NoDisk_Empty()
        {
            IECDiskDrive drive = new IECDiskDrive(8);
            Assert.That(drive.HasDisk, Is.False);
            Assert.That(drive.GetDirectoryProgram(), Is.Empty);
            Assert.That(drive.GetFile("X"), Is.Null);
        }
    }
}
