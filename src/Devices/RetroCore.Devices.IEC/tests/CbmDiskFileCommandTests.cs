//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// What the file commands do to a disk image or a host folder, beyond what the table of
    /// <see cref="BuiltInDriveCommandTests"/> can show.
    /// </summary>
    [TestFixture]
    public sealed class CbmDiskFileCommandTests
    {
        private static readonly byte[] Demo = { 0x01, 0x08, 0xAA, 0xBB };

        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "cbmfiles_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                string[] files = Directory.GetFiles(_folder);
                for (int i = 0; i < files.Length; i++)
                {
                    File.SetAttributes(files[i], FileAttributes.Normal);
                }
                Directory.Delete(_folder, true);
            }
        }

        // ── Disk images ──

        /// <summary>
        /// A format with an ID gives the same empty disk as <see cref="BlankCbmDisk"/> and
        /// <see cref="D81PhysicalDisk.NewFormattedImage"/>, which the ROM tests check. One
        /// without an ID leaves the old blocks as they are.
        /// </summary>
        /// <param name="kind">The kind of image.</param>
        [TestCase("d64")]
        [TestCase("d71")]
        [TestCase("d81")]
        public void Format_GivesAnEmptyDisk_AndWipesTheBlocksOnlyWithAnId(string kind)
        {
            byte[] empty = Blank(kind);
            byte[] bytes = new byte[empty.Length];
            Array.Fill(bytes, (byte)0xA7);
            Assert.That(Open(kind, bytes).Format("TEST DISK", "T1"), Is.True);
            Assert.That(bytes, Is.EqualTo(empty), "with an ID");

            CbmSectorDiskImage disk = Open(kind, bytes);
            Assert.That(disk.WriteFile("OLD", Demo), Is.True);
            byte[] firstBlock = bytes.AsSpan(0, 256).ToArray();
            Assert.That(disk.Format("TEST DISK", null), Is.True);
            Assert.That(disk.Directory(), Is.Empty);
            Assert.That(bytes.AsSpan(0, 256).ToArray(), Is.EqualTo(firstBlock), "the block of the old file, without an ID");
            Assert.That(disk.BlocksFree, Is.EqualTo(Open(kind, empty).BlocksFree));
        }

        /// <summary>
        /// The directory gets more sectors when more than eight files are on the disk, and the
        /// files are gone and every block is free again after scratching them all.
        /// </summary>
        /// <param name="kind">The kind of image.</param>
        /// <param name="most">Files a full directory holds: 8 for each sector of its track that is left.</param>
        [TestCase("d64", 144)]
        [TestCase("d71", 144)]
        [TestCase("d81", 296)]
        public void Directory_GrowsUntilItsTrackIsFull(string kind, int most)
        {
            CbmSectorDiskImage disk = Open(kind, Blank(kind));
            int free = disk.BlocksFree;
            for (int i = 0; i < most; i++)
            {
                Assert.That(disk.WriteFile("FILE" + i, new byte[] { (byte)i, 1 }), Is.True, "file " + i);
            }
            Assert.That(disk.WriteFile("ONE MORE", Demo), Is.False, "the directory is full");
            Assert.That(disk.BlocksFree, Is.EqualTo(free - most), "the file that was refused took no block");
            Assert.That(disk.ReadFile("FILE" + (most - 1)), Is.EqualTo(new byte[] { (byte)(most - 1), 1 }));

            Assert.That(disk.Scratch("*"), Is.EqualTo(most));
            Assert.That(disk.BlocksFree, Is.EqualTo(free));
        }

        /// <summary>A two-sided disk is filled on both sides: as many blocks as it says are free.</summary>
        [Test]
        public void D71_AFileMayBeAsLongAsTheBlocksFree()
        {
            CbmSectorDiskImage disk = Open("d71", Blank("d71"));
            byte[] data = LleDriveTestRig.Pattern(BlankCbmDisk.BlocksFree70 * 254, 11);
            Assert.That(disk.WriteFile("BIG", data), Is.True);
            Assert.That(disk.BlocksFree, Is.EqualTo(0));
            Assert.That(disk.ReadFile("BIG"), Is.EqualTo(data));
            Assert.That(disk.Validate(out _, out _), Is.True);
            Assert.That(disk.BlocksFree, Is.EqualTo(0), "validate finds the same");
        }

        /// <summary>A file that is replaced by one that does not fit is still there, whole.</summary>
        [Test]
        public void Write_ThatDoesNotFit_LeavesTheOldFile()
        {
            byte[] bytes = Blank("d64");
            CbmSectorDiskImage disk = Open("d64", bytes);
            Assert.That(disk.WriteFile("KEEP", Demo), Is.True);
            byte[] before = (byte[])bytes.Clone();

            Assert.That(disk.WriteFile("KEEP", new byte[BlankCbmDisk.BlocksFree35 * 254]), Is.False);
            Assert.That(disk.AppendFile("KEEP", new byte[BlankCbmDisk.BlocksFree35 * 254]), Is.False);
            Assert.That(bytes, Is.EqualTo(before), "every byte of the disk");
        }

        /// <summary>
        /// Validate gives back blocks that belong to no file and takes a file off that was never
        /// closed (bit 7 of its type byte is 0; measured on the 1541 ROM).
        /// </summary>
        [Test]
        public void Validate_FreesLostBlocks_AndRemovesAnUnclosedFile()
        {
            byte[] bytes = Blank("d64");
            CbmSectorDiskImage disk = Open("d64", bytes);
            Assert.That(disk.WriteFile("GOOD", Demo), Is.True);
            Assert.That(disk.WriteFile("LOST", new byte[1000]), Is.True);
            int lost = BlankCbmDisk.Offset(18, 1) + 32;
            bytes[lost + 2] &= 0x7F;
            Assert.That(disk.Directory()[1].Closed, Is.False);

            Assert.That(disk.Validate(out _, out _), Is.True);
            Assert.That(disk.Directory(), Has.Count.EqualTo(1));
            Assert.That(disk.BlocksFree, Is.EqualTo(BlankCbmDisk.BlocksFree35 - 1));
            Assert.That(disk.ReadFile("GOOD"), Is.EqualTo(Demo));
        }

        /// <summary>
        /// Scratching a file that was never closed takes its name away but not its blocks
        /// (measured on the 1541 ROM: 643 blocks free before and after).
        /// </summary>
        [Test]
        public void Scratch_OfAnUnclosedFile_LeavesItsBlocksTaken()
        {
            byte[] bytes = Blank("d64");
            CbmSectorDiskImage disk = Open("d64", bytes);
            Assert.That(disk.WriteFile("OPEN", new byte[1000]), Is.True);
            bytes[BlankCbmDisk.Offset(18, 1) + 2] &= 0x7F;
            int free = disk.BlocksFree;

            Assert.That(disk.Scratch("OPEN"), Is.EqualTo(1));
            Assert.That(disk.Directory(), Is.Empty);
            Assert.That(disk.BlocksFree, Is.EqualTo(free));
        }

        /// <summary>
        /// Two files that share a block: validate says where (status 71 on the drive) and
        /// changes nothing.
        /// </summary>
        [Test]
        public void Validate_OfABrokenDisk_Is71_AndChangesNothing()
        {
            byte[] bytes = Blank("d64");
            CbmSectorDiskImage disk = Open("d64", bytes);
            Assert.That(disk.WriteFile("ONE", Demo), Is.True);
            Assert.That(disk.WriteFile("TWO", Demo), Is.True);
            int entries = BlankCbmDisk.Offset(18, 1);
            bytes[entries + 32 + 3] = bytes[entries + 3];
            bytes[entries + 32 + 4] = bytes[entries + 4];
            byte[] before = (byte[])bytes.Clone();

            IECDiskDrive drive = new IECDiskDrive(8);
            drive.Mount(disk);
            drive.Open(15, "V");
            Assert.That(drive.Status, Is.EqualTo("71,DIR ERROR,01,00"), "track 1 sector 0 is the first block of ONE");
            Assert.That(bytes, Is.EqualTo(before));
        }

        /// <summary>
        /// A 1581 partition is a run of blocks: validate keeps all 120 and scratch gives them
        /// back (both measured on the 1581 ROM with a partition of this size at 10,0).
        /// </summary>
        [Test]
        public void Partition1581_IsKeptByValidate_AndFreedByScratch()
        {
            byte[] bytes = Blank("d81");
            CbmSectorDiskImage disk = Open("d81", bytes);
            int entry = D81PhysicalDisk.LogicalOffset(40, 3);
            byte[] partition = { 0x85, 10, 0, (byte)'P' };
            Array.Copy(partition, 0, bytes, entry + 2, partition.Length);
            for (int i = 1; i < 16; i++)
            {
                bytes[entry + 5 + i] = 0xA0;
            }
            bytes[entry + 30] = 120;

            Assert.That(disk.Validate(out _, out _), Is.True);
            Assert.That(disk.BlocksFree, Is.EqualTo(3160 - 120));
            Assert.That(disk.Scratch("P"), Is.EqualTo(1));
            Assert.That(disk.BlocksFree, Is.EqualTo(3160));
        }

        // ── A folder of the host ──

        /// <summary>A sequential file keeps its type and name: it goes into a PC64 container.</summary>
        [Test]
        public void Folder_KeepsTypeAndName()
        {
            FolderDiskImage disk = new FolderDiskImage(_folder);
            Assert.That(disk.WriteFile("NOTES", Demo, CbmFileType.SEQ), Is.True);
            Assert.That(disk.WriteFile("A/B?", Demo), Is.True);

            Assert.That(File.Exists(Path.Combine(_folder, "NOTES.S00")), Is.True);
            Assert.That(disk.FindFile("NOTES")!.Type, Is.EqualTo(CbmFileType.SEQ));
            Assert.That(disk.ReadFile("NOTES"), Is.EqualTo(Demo));
            Assert.That(disk.FindFile("A/B?")!.Type, Is.EqualTo(CbmFileType.PRG), "a name the host cannot hold");
            Assert.That(disk.AppendFile("NOTES", new byte[] { 0x0D }), Is.True);
            Assert.That(disk.ReadFile("NOTES"), Is.EqualTo(new byte[] { 0x01, 0x08, 0xAA, 0xBB, 0x0D }));
        }

        /// <summary>Replacing a file whose host name has other capitals does not make a second one.</summary>
        [Test]
        public void Folder_ReplacesTheFileThatIsThere()
        {
            File.WriteAllBytes(Path.Combine(_folder, "demo.PRG"), Demo);
            FolderDiskImage disk = new FolderDiskImage(_folder);
            Assert.That(disk.WriteFile("DEMO", new byte[] { 1, 2, 3 }), Is.True);
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(Path.Combine(_folder, "demo.PRG")), Is.EqualTo(new byte[] { 1, 2, 3 }));

            Assert.That(disk.WriteFile("DEMO", Demo, CbmFileType.SEQ), Is.True, "with another type");
            Assert.That(disk.Directory(), Has.Count.EqualTo(1));
            Assert.That(disk.Directory()[0].Type, Is.EqualTo(CbmFileType.SEQ));
        }

        /// <summary>Rename keeps the bytes and the type, for a plain file and for a container.</summary>
        [Test]
        public void Folder_Renames()
        {
            FolderDiskImage disk = new FolderDiskImage(_folder);
            Assert.That(disk.WriteFile("ONE", Demo), Is.True);
            Assert.That(disk.WriteFile("TWO", Demo, CbmFileType.SEQ), Is.True);
            Assert.That(disk.Rename("ONE", "FIRST"), Is.True);
            Assert.That(disk.Rename("TWO", "SECOND"), Is.True);

            Assert.That(disk.Directory(), Has.Count.EqualTo(2));
            Assert.That(File.Exists(Path.Combine(_folder, "FIRST.prg")), Is.True);
            Assert.That(disk.FindFile("SECOND")!.Type, Is.EqualTo(CbmFileType.SEQ));
            Assert.That(disk.ReadFile("SECOND"), Is.EqualTo(Demo));
        }

        /// <summary>
        /// Scratch deletes the files that match, but not one that is marked read-only on the
        /// host, and a folder is never formatted: status 26 and every file still there.
        /// </summary>
        [Test]
        public void Folder_ScratchDeletes_ButReadOnlyFilesStay_AndFormatIsRefused()
        {
            File.WriteAllBytes(Path.Combine(_folder, "one.prg"), Demo);
            File.WriteAllBytes(Path.Combine(_folder, "two.prg"), Demo);
            File.WriteAllBytes(Path.Combine(_folder, "keep.prg"), Demo);
            File.SetAttributes(Path.Combine(_folder, "keep.prg"), FileAttributes.ReadOnly);
            IECDiskDrive drive = new IECDiskDrive(8);
            drive.Mount(_folder);

            drive.Open(15, "N:FRESH,Z9");
            Assert.That(drive.Status, Is.EqualTo("26, WRITE PROTECT ON,18,00"));
            Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(3));

            drive.Open(15, "S:ONE");
            Assert.That(drive.Status, Is.EqualTo("01, FILES SCRATCHED,01,00"));
            Assert.That(File.Exists(Path.Combine(_folder, "one.prg")), Is.False);

            drive.Open(15, "S:*");
            Assert.That(drive.Status, Is.EqualTo("01, FILES SCRATCHED,01,00"));
            Assert.That(Directory.GetFiles(_folder), Is.EqualTo(new string[] { Path.Combine(_folder, "keep.prg") }));
        }

        private static byte[] Blank(string kind)
        {
            switch (kind)
            {
                case "d64":
                    return BlankCbmDisk.Build35();
                case "d71":
                    return BlankCbmDisk.Build70();
                default:
                    return D81PhysicalDisk.NewFormattedImage("TEST DISK", "T1");
            }
        }

        private static CbmSectorDiskImage Open(string kind, byte[] bytes)
        {
            return kind == "d81" ? new D81DiskImage(bytes) : new CbmDiskImage(bytes);
        }
    }
}
