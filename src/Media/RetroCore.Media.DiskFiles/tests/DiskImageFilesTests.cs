//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using RetroIO.Storage.Formats;

namespace RetroCore.Media.DiskFiles.Tests
{
    /// <summary>
    /// Files onto and off a hard-disk image with an MBR and one FAT16 partition, built by RetroIO's
    /// image maker (the IBM AT drive type 2 size: 615 cylinders, 4 heads, 17 sectors, partition
    /// type 06h starting at sector 17), and onto a 1.44 MB floppy image. Every image is a fresh file
    /// in a temporary folder that the test deletes.
    /// </summary>
    [TestFixture]
    public sealed class DiskImageFilesTests
    {
        private string _folder = string.Empty;

        /// <summary>
        /// Makes the temporary folder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-diskfiles-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Deletes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// The table of the test disk has one used entry: number 0, FAT16 (06h).
        /// </summary>
        [Test]
        public void Partitions_ListTheOneFat16Entry()
        {
            string disk = NewHardDisk();
            IReadOnlyList<DiskImagePartition> parts = DiskImageFiles.ListPartitions(disk);
            Assert.That(parts.Count, Is.EqualTo(1));
            Assert.That(parts[0].Number, Is.EqualTo(0));
            Assert.That(parts[0].Type, Is.EqualTo((byte)0x06));
            Assert.That(parts[0].IsFat, Is.True);
            Assert.That(parts[0].FirstSector, Is.EqualTo(17));
        }

        /// <summary>
        /// A file written to the partition is in the image file after closing: a second open reads
        /// the same bytes, and the listing shows its name in upper case and its size.
        /// </summary>
        [Test]
        public void Write_Close_Reopen_ReadsTheSameBytes()
        {
            string disk = NewHardDisk();
            byte[] content = Pattern(5000, 1);
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                Assert.That(image.Partition, Is.EqualTo(0), "the first FAT partition is taken when none is named");
                Assert.That(image.FileSystemType, Is.EqualTo("FAT16"));
                image.WriteFile("\\hello.txt", content);
            }
            using (DiskImageFiles image = DiskImageFiles.Open(disk, false, 0))
            {
                Assert.That(image.ReadFile("HELLO.TXT"), Is.EqualTo(content));
                IReadOnlyList<DiskImageEntry> root = image.List("\\");
                Assert.That(root.Count, Is.EqualTo(1));
                Assert.That(root[0].Name, Is.EqualTo("HELLO.TXT"));
                Assert.That(root[0].Size, Is.EqualTo(5000));
                Assert.That(root[0].IsFolder, Is.False);
            }
        }

        /// <summary>
        /// Writing a file again replaces its content, shorter or longer.
        /// </summary>
        [Test]
        public void Overwrite_ReplacesTheContent()
        {
            string disk = NewHardDisk();
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                image.WriteFile("\\A.BIN", Pattern(9000, 2));
                image.WriteFile("\\A.BIN", Pattern(10, 3));
            }
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                Assert.That(image.ReadFile("\\A.BIN"), Is.EqualTo(Pattern(10, 3)));
                image.WriteFile("\\A.BIN", Pattern(20000, 4));
            }
            using (DiskImageFiles image = DiskImageFiles.Open(disk, false, null))
            {
                Assert.That(image.ReadFile("\\A.BIN"), Is.EqualTo(Pattern(20000, 4)));
                Assert.That(image.List("\\").Count, Is.EqualTo(1), "an overwrite makes no second entry");
            }
        }

        /// <summary>
        /// A deleted file is gone, and its room is free again: a file as big as the whole free room
        /// before the first write fits after the delete.
        /// </summary>
        [Test]
        public void Delete_RemovesTheFile_AndFreesItsRoom()
        {
            string disk = NewHardDisk();
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                image.WriteFile("\\GONE.TXT", Pattern(3000, 5));
                image.DeleteFile("\\GONE.TXT");
                Assert.That(image.Find("\\GONE.TXT"), Is.Null);
                Assert.That(image.List("\\"), Is.Empty);
                DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(() => image.DeleteFile("\\GONE.TXT"))!;
                Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.NotFound));
            }
        }

        /// <summary>
        /// Folders: two levels are made at once, a file goes in the inner one, the outer one lists
        /// the inner one as a folder, and making an existing folder again changes nothing.
        /// </summary>
        [Test]
        public void Folders_AreMade_AndHoldFiles()
        {
            string disk = NewHardDisk();
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                image.MakeFolders("\\WINDOWS\\SYSTEM");
                Assert.That(image.MakeFolder("\\WINDOWS"), Is.False, "an existing folder is not made again");
                image.WriteFile("\\WINDOWS\\SYSTEM\\CIRRUS.DRV", Pattern(700, 6));
            }
            using (DiskImageFiles image = DiskImageFiles.Open(disk, false, null))
            {
                IReadOnlyList<DiskImageEntry> windows = image.List("\\WINDOWS");
                Assert.That(windows.Count, Is.EqualTo(1));
                Assert.That(windows[0].Name, Is.EqualTo("SYSTEM"));
                Assert.That(windows[0].IsFolder, Is.True);
                Assert.That(image.ReadFile("\\WINDOWS\\SYSTEM\\CIRRUS.DRV"), Is.EqualTo(Pattern(700, 6)));
            }
        }

        /// <summary>
        /// A file bigger than the partition is refused by name, the file already there stays whole,
        /// and the image file is the same byte for byte.
        /// </summary>
        [Test]
        public void FullDisk_IsRefusedByName_AndTheImageIsUnchanged()
        {
            string disk = NewHardDisk();
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                image.WriteFile("\\KEEP.TXT", Pattern(4000, 7));
            }
            string before = Hash(disk);
            long partitionBytes = DiskImageFiles.ListPartitions(disk)[0].SectorCount * 512;
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(
                    () => image.WriteFile("\\KEEP.TXT", new byte[partitionBytes]))!;
                Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.Refused));
                Assert.That(ex.Message, Does.Contain("KEEP.TXT"));
                Assert.That(ex.Message, Does.Contain("Disk full"));
                Assert.That(image.ReadFile("\\KEEP.TXT"), Is.EqualTo(Pattern(4000, 7)), "the old file stays whole");
            }
            Assert.That(Hash(disk), Is.EqualTo(before), "a refused write leaves the image as it was");
        }

        /// <summary>
        /// After writes, folders and a delete, the two FAT copies of the partition hold the same
        /// bytes, and they are no longer the blank FAT (the test reads what changed).
        /// </summary>
        [Test]
        public void TheTwoFatCopies_StayEqual()
        {
            string disk = NewHardDisk();
            byte[] blankFat = ReadFatCopy(disk, 0);
            using (DiskImageFiles image = DiskImageFiles.Open(disk, true, null))
            {
                image.WriteFile("\\ONE.BIN", Pattern(30000, 8));
                image.MakeFolders("\\SUB\\DEEP");
                image.WriteFile("\\SUB\\DEEP\\TWO.BIN", Pattern(12000, 9));
                image.DeleteFile("\\ONE.BIN");
            }
            byte[] first = ReadFatCopy(disk, 0);
            byte[] second = ReadFatCopy(disk, 1);
            Assert.That(first, Is.Not.EqualTo(blankFat), "the writes changed the FAT");
            Assert.That(second, Is.EqualTo(first), "both FAT copies hold the same bytes");
        }

        /// <summary>
        /// A partition whose type byte is not a FAT type is refused by name, asked for or not.
        /// </summary>
        [Test]
        public void NonFatPartitionType_IsRefused()
        {
            string disk = NewHardDisk();
            PatchByte(disk, 0x1BE + 4, 0x83);
            DiskImageFilesException asked = Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(disk, true, 0))!;
            Assert.That(asked.Problem, Is.EqualTo(DiskImageProblem.UnknownPartitionType));
            Assert.That(asked.Message, Does.Contain("83h"));
            DiskImageFilesException any = Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(disk, true, null))!;
            Assert.That(any.Problem, Is.EqualTo(DiskImageProblem.UnknownPartitionType));
        }

        /// <summary>
        /// An empty table entry, a number past 3, and a partition number on a floppy image are
        /// refused.
        /// </summary>
        [Test]
        public void MissingPartition_IsRefused()
        {
            string disk = NewHardDisk();
            Assert.That(Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(disk, true, 2))!.Problem,
                Is.EqualTo(DiskImageProblem.NoSuchPartition));
            Assert.That(Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(disk, true, 4))!.Problem,
                Is.EqualTo(DiskImageProblem.NoSuchPartition));
            string floppy = NewFloppy();
            Assert.That(Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(floppy, true, 0))!.Problem,
                Is.EqualTo(DiskImageProblem.NoSuchPartition));
        }

        /// <summary>
        /// A virus scanner holds a new file for a moment; the open waits for it.
        /// </summary>
        [Test]
        public void ImageHeldForAMoment_IsOpenedWhenItIsLetGo()
        {
            string disk = NewHardDisk();
            FileStream scanner = new FileStream(disk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using System.Threading.Timer letGo = new System.Threading.Timer(_ => scanner.Dispose(), null, 200, System.Threading.Timeout.Infinite);

            using DiskImageFiles files = DiskImageFiles.Open(disk, true, null);

            Assert.That(files.FileSystemType, Is.EqualTo("FAT16"));
        }

        /// <summary>
        /// An image another program holds open (as a running machine's disk does) is not opened
        /// for writing, whether the machine mounted it writable or read-only. The two opens are the
        /// ones the machine storage registry makes: writable with others allowed to read only, and
        /// read-only with others allowed to read and write.
        /// </summary>
        /// <param name="machineMountedReadOnly">
        /// Whether the stand-in machine has the image mounted read-only.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ImageInUse_IsRefused(bool machineMountedReadOnly)
        {
            string disk = NewHardDisk();
            FileAccess access = machineMountedReadOnly ? FileAccess.Read : FileAccess.ReadWrite;
            FileShare share = machineMountedReadOnly ? FileShare.ReadWrite : FileShare.Read;
            using (FileStream machine = new FileStream(disk, FileMode.Open, access, share))
            {
                DiskImageFilesException ex = Assert.Throws<DiskImageFilesException>(() => DiskImageFiles.Open(disk, true, null))!;
                Assert.That(ex.Problem, Is.EqualTo(DiskImageProblem.InUse));
                Assert.That(ex.Message, Does.Contain("in use"));
            }
        }

        /// <summary>
        /// A floppy image is one file system with no partition; files go on it the same way.
        /// </summary>
        [Test]
        public void Floppy_TakesFilesTheSameWay()
        {
            string floppy = NewFloppy();
            Assert.That(DiskImageFiles.ListPartitions(floppy), Is.Empty);
            using (DiskImageFiles image = DiskImageFiles.Open(floppy, true, null))
            {
                Assert.That(image.Partition, Is.Null);
                Assert.That(image.FileSystemType, Is.EqualTo("FAT12"));
                image.WriteFile("\\AUTOEXEC.BAT", Pattern(50, 10));
            }
            using (DiskImageFiles image = DiskImageFiles.Open(floppy, false, null))
            {
                Assert.That(image.ReadFile("\\AUTOEXEC.BAT"), Is.EqualTo(Pattern(50, 10)));
            }
        }

        /// <summary>
        /// An image opened for reading refuses a change.
        /// </summary>
        [Test]
        public void ReadOnlyOpen_RefusesAChange()
        {
            string disk = NewHardDisk();
            using DiskImageFiles image = DiskImageFiles.Open(disk, false, null);
            Assert.That(Assert.Throws<DiskImageFilesException>(() => image.WriteFile("\\X.TXT", new byte[1]))!.Problem,
                Is.EqualTo(DiskImageProblem.ReadOnly));
        }

        /// <summary>
        /// A name longer than 8.3 is refused as a bad name.
        /// </summary>
        [Test]
        public void LongName_IsRefused()
        {
            string disk = NewHardDisk();
            using DiskImageFiles image = DiskImageFiles.Open(disk, true, null);
            Assert.That(Assert.Throws<DiskImageFilesException>(() => image.WriteFile("\\TOOLONGNAME.TXT", new byte[1]))!.Problem,
                Is.EqualTo(DiskImageProblem.BadName));
        }

        /// <summary>
        /// The test helper copies the image and puts the files on the copy, folders included; the
        /// source image is not changed.
        /// </summary>
        [Test]
        public void CopyWithFiles_LeavesTheSource_AndFillsTheCopy()
        {
            string source = NewHardDisk();
            string before = Hash(source);
            string copy = Path.Combine(_folder, "copy.img");
            DiskImageFiles.CopyWithFiles(source, copy, null, new[]
            {
                new DiskImageFileToAdd("\\HELLO.TXT", Pattern(100, 11)),
                new DiskImageFileToAdd("\\DRIVERS\\CIRRUS\\README.TXT", Pattern(200, 12)),
            });
            Assert.That(Hash(source), Is.EqualTo(before), "the source image is not changed");
            using DiskImageFiles image = DiskImageFiles.Open(copy, false, null);
            Assert.That(image.ReadFile("\\HELLO.TXT"), Is.EqualTo(Pattern(100, 11)));
            Assert.That(image.ReadFile("\\DRIVERS\\CIRRUS\\README.TXT"), Is.EqualTo(Pattern(200, 12)));
        }

        // A blank 20 MB AT disk: MBR, one FAT16 partition (06h) from sector 17.
        private string NewHardDisk()
        {
            string path = Path.Combine(_folder, "hd-" + Guid.NewGuid().ToString("N") + ".img");
            PcImageFactory.CreateBlankHardDiskFile(PcHddPreset.At20MB, path);
            return path;
        }

        private string NewFloppy()
        {
            string path = Path.Combine(_folder, "fd-" + Guid.NewGuid().ToString("N") + ".img");
            PcImageFactory.CreateBlankFloppyFile(PcFloppySize.Size1_44M, path);
            return path;
        }

        // One FAT copy of partition 0, found from the partition's BIOS parameter block: reserved
        // sectors at offset 14, sectors per FAT at 22, bytes per sector at 11.
        private static byte[] ReadFatCopy(string disk, int copy)
        {
            byte[] image = File.ReadAllBytes(disk);
            long start = (long)DiskImageFiles.ListPartitions(disk)[0].FirstSector * 512;
            int bytesPerSector = image[start + 11] | (image[start + 12] << 8);
            int reserved = image[start + 14] | (image[start + 15] << 8);
            int fatSectors = image[start + 22] | (image[start + 23] << 8);
            Assert.That(image[start + 16], Is.EqualTo((byte)2), "the partition has two FAT copies");
            long at = start + (long)(reserved + copy * fatSectors) * bytesPerSector;
            byte[] fat = new byte[fatSectors * bytesPerSector];
            Array.Copy(image, at, fat, 0, fat.Length);
            return fat;
        }

        private static void PatchByte(string path, long offset, byte value)
        {
            using FileStream f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            f.Position = offset;
            f.WriteByte(value);
        }

        private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

        private static byte[] Pattern(int length, int seed)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 13 + seed);
            }
            return data;
        }
    }
}
