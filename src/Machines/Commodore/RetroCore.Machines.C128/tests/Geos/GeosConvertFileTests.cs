//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Tests of <see cref="GeosConvertFile"/> on an empty disk and convert files made here
    /// (no GEOS bytes): what is put on the disk is read back by following the sector chains
    /// with code of this file.
    /// </summary>
    [TestFixture]
    public class GeosConvertFileTests
    {
        private const int Block = 254;
        private const int EmptyDiskFree = 664;

        // An empty 1581 disk: 79 tracks of 40 sectors, track 40 (the system track) not counted.
        private const int Empty1581Free = 3160;

        /// <summary>
        /// A file in one piece: the directory entry has the name, type and GEOS fields of the
        /// convert file, the header block and the data read back byte for byte, and the block
        /// map counts the blocks used.
        /// </summary>
        [Test]
        public void FileInOnePiece_IsOnTheDisk_ByteForByte()
        {
            byte[] disk = EmptyDisk();
            byte[] data = Pattern(600, 3);
            byte[] cvt = Cvt("ONE PIECE", 0, Pattern(Block, 9), data, null);

            GeosConvertFile.PutOnDisk(disk, cvt);

            int entry = Offset(18, 1);
            Assert.That(disk[entry + 2], Is.EqualTo(0x83), "file type");
            Assert.That(NameAt(disk, entry), Is.EqualTo("ONE PIECE"));
            Assert.That(disk[entry + 0x17], Is.EqualTo(0), "GEOS structure");
            Assert.That(disk[entry + 0x18], Is.EqualTo(6), "GEOS type");
            int header = Offset(disk[entry + 0x15], disk[entry + 0x16]);
            Assert.That(disk[header], Is.EqualTo(0x00));
            Assert.That(disk[header + 1], Is.EqualTo(0xFF));
            Assert.That(Slice(disk, header + 2, Block), Is.EqualTo(Pattern(Block, 9)), "header block");
            Assert.That(Chain(disk, disk[entry + 3], disk[entry + 4]), Is.EqualTo(data), "data");
            // 600 bytes = 3 blocks, plus the header block.
            Assert.That(GeosConvertFile.FreeBlocks(disk), Is.EqualTo(EmptyDiskFree - 4));
        }

        /// <summary>
        /// A file made of records: the record list on the disk points to each record's chain,
        /// a record with nothing in it stays 00 FF, and each record reads back byte for byte.
        /// </summary>
        [Test]
        public void FileOfRecords_EveryRecordIsOnTheDisk_AndTheEmptyOneStaysEmpty()
        {
            byte[] disk = EmptyDisk();
            byte[][] records = { Pattern(300, 1), Array.Empty<byte>(), Pattern(254, 2), Pattern(5, 7) };
            byte[] cvt = Cvt("RECORDS", 1, Pattern(Block, 4), null, records);

            GeosConvertFile.PutOnDisk(disk, cvt);

            int entry = Offset(18, 1);
            Assert.That(disk[entry + 0x17], Is.EqualTo(1), "GEOS structure");
            int list = Offset(disk[entry + 3], disk[entry + 4]);
            Assert.That(disk[list], Is.EqualTo(0x00));
            Assert.That(disk[list + 1], Is.EqualTo(0xFF));
            Assert.That(Chain(disk, disk[list + 2], disk[list + 3]), Is.EqualTo(records[0]), "record 0");
            Assert.That(disk[list + 4], Is.EqualTo(0x00), "record 1 has nothing in it");
            Assert.That(disk[list + 5], Is.EqualTo(0xFF));
            Assert.That(Chain(disk, disk[list + 6], disk[list + 7]), Is.EqualTo(records[2]), "record 2");
            Assert.That(Chain(disk, disk[list + 8], disk[list + 9]), Is.EqualTo(records[3]), "record 3");
            Assert.That(disk[list + 10], Is.EqualTo(0x00), "end of the list");
            Assert.That(disk[list + 11], Is.EqualTo(0x00));
            // 2 + 1 + 1 data blocks, the list and the header block.
            Assert.That(GeosConvertFile.FreeBlocks(disk), Is.EqualTo(EmptyDiskFree - 6));
        }

        /// <summary>
        /// Putting a file of a name that is on the disk replaces it: same directory entry, the
        /// old blocks free again, the new data there.
        /// </summary>
        [Test]
        public void SameName_ReplacesTheFile_InItsDirectoryPlace_AndFreesTheOldBlocks()
        {
            byte[] disk = EmptyDisk();
            GeosConvertFile.PutOnDisk(disk, Cvt("FIRST", 0, Pattern(Block, 1), Pattern(100, 1), null));
            byte[][] old = { Pattern(700, 5), Pattern(10, 6) };
            GeosConvertFile.PutOnDisk(disk, Cvt("SECOND", 1, Pattern(Block, 2), null, old));
            byte[] newData = Pattern(50, 8);

            GeosConvertFile.PutOnDisk(disk, Cvt("SECOND", 0, Pattern(Block, 3), newData, null));

            int entry = Offset(18, 1) + 32;
            Assert.That(NameAt(disk, entry), Is.EqualTo("SECOND"), "second directory entry");
            Assert.That(disk[Offset(18, 1) + 64 + 2], Is.EqualTo(0), "no third entry");
            Assert.That(Chain(disk, disk[entry + 3], disk[entry + 4]), Is.EqualTo(newData));
            // FIRST: 1 + header. SECOND now: 1 + header.
            Assert.That(GeosConvertFile.FreeBlocks(disk), Is.EqualTo(EmptyDiskFree - 4));
        }

        /// <summary>Deleting a file made of records frees all its blocks and its entry.</summary>
        [Test]
        public void Delete_FreesEveryBlock()
        {
            string path = Path.Combine(Path.GetTempPath(), "rc-cvt-" + Guid.NewGuid().ToString("N") + ".d64");
            try
            {
                byte[] disk = EmptyDisk();
                byte[][] records = { Pattern(700, 5), Pattern(10, 6) };
                GeosConvertFile.PutOnDisk(disk, Cvt("GONE", 1, Pattern(Block, 2), null, records));
                File.WriteAllBytes(path, disk);

                Assert.That(GeosConvertFile.DeleteFromDiskFile(path, "GONE"), Is.True);
                Assert.That(GeosConvertFile.DeleteFromDiskFile(path, "GONE"), Is.False, "not there a second time");

                byte[] after = File.ReadAllBytes(path);
                Assert.That(GeosConvertFile.FreeBlocks(after), Is.EqualTo(EmptyDiskFree));
                Assert.That(after[Offset(18, 1) + 2], Is.EqualTo(0), "entry empty");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A file without the convert text is refused.</summary>
        [Test]
        public void NoConvertText_IsRefused()
        {
            byte[] cvt = Cvt("BAD", 0, Pattern(Block, 1), Pattern(10, 1), null);
            cvt[31] = (byte)'X';

            Assert.Throws<InvalidDataException>(() => GeosConvertFile.PutOnDisk(EmptyDisk(), cvt));
        }

        /// <summary>A file larger than the free room is refused with "the disk is full".</summary>
        [Test]
        public void NoRoom_IsRefused()
        {
            byte[] cvt = Cvt("BIG", 0, Pattern(Block, 1), Pattern(EmptyDiskFree * Block, 1), null);

            InvalidDataException? error = Assert.Throws<InvalidDataException>(() => GeosConvertFile.PutOnDisk(EmptyDisk(), cvt));
            Assert.That(error!.Message, Does.Contain("full"));
        }

        /// <summary>
        /// On a 1581 image the entry goes into the first directory sector 40/3, the header
        /// block and the data read back byte for byte with 40 sectors on every track, and the
        /// block map of 40/1 counts the blocks used.
        /// </summary>
        [Test]
        public void On1581_FileInOnePiece_IsOnTheDisk_ByteForByte()
        {
            byte[] disk = Empty1581Disk();
            byte[] data = Pattern(600, 3);

            GeosConvertFile.PutOnDisk(disk, Cvt("ONE PIECE", 0, Pattern(Block, 9), data, null));

            int entry = Offset1581(40, 3);
            Assert.That(disk[entry + 2], Is.EqualTo(0x83), "file type");
            Assert.That(NameAt(disk, entry), Is.EqualTo("ONE PIECE"));
            Assert.That(disk[entry + 0x15], Is.EqualTo(1), "header block on track 1, the first free one");
            int header = Offset1581(disk[entry + 0x15], disk[entry + 0x16]);
            Assert.That(disk[header + 1], Is.EqualTo(0xFF));
            Assert.That(Slice(disk, header + 2, Block), Is.EqualTo(Pattern(Block, 9)), "header block");
            Assert.That(Chain1581(disk, disk[entry + 3], disk[entry + 4]), Is.EqualTo(data), "data");
            Assert.That(GeosConvertFile.FreeBlocks(disk), Is.EqualTo(Empty1581Free - 4));
            // Track 1's entry in 40/1: free count 40 - 4, sectors 0 to 3 no longer free.
            Assert.That(disk[Offset1581(40, 1) + 16], Is.EqualTo(36), "free count of track 1");
            Assert.That(disk[Offset1581(40, 1) + 17], Is.EqualTo(0xF0), "bits of sectors 0 to 7 of track 1");
        }

        /// <summary>
        /// A file larger than tracks 1 to 39 goes on after the system track: track 40 is left
        /// alone, the blocks on track 41 are counted in the second map sector 40/2, and the
        /// whole file reads back.
        /// </summary>
        [Test]
        public void On1581_AFileLargerThanTheFirstHalf_SkipsTheSystemTrack_AndUsesTheSecondMapSector()
        {
            byte[] disk = Empty1581Disk();
            byte[] systemTrackBefore = Slice(disk, Offset1581(40, 3), 37 * 256);
            // 39 tracks of 40 sectors = 1560 blocks before the system track. Header block +
            // 1569 data blocks = 1570: ten of them land on track 41.
            byte[] data = Pattern(1569 * Block, 7);

            GeosConvertFile.PutOnDisk(disk, Cvt("LARGE", 0, Pattern(Block, 4), data, null));

            int entry = Offset1581(40, 3);
            Assert.That(Chain1581(disk, disk[entry + 3], disk[entry + 4]), Is.EqualTo(data), "data");
            Assert.That(GeosConvertFile.FreeBlocks(disk), Is.EqualTo(Empty1581Free - 1570));
            Assert.That(disk[Offset1581(40, 2) + 16], Is.EqualTo(30), "free count of track 41, in the second map sector");
            Assert.That(disk[Offset1581(40, 1) + 16 + (38 * 6)], Is.EqualTo(0), "free count of track 39");
            // Sectors 4 to 39 of the system track hold nothing of the file (sector 3 got the entry).
            Assert.That(Slice(disk, Offset1581(40, 4), 36 * 256), Is.EqualTo(Slice(systemTrackBefore, 256, 36 * 256)), "system track untouched");
        }

        /// <summary>Deleting a file made of records from a 1581 image frees all its blocks.</summary>
        [Test]
        public void On1581_Delete_FreesEveryBlock()
        {
            string path = Path.Combine(Path.GetTempPath(), "rc-cvt-" + Guid.NewGuid().ToString("N") + ".d81");
            try
            {
                byte[] disk = Empty1581Disk();
                byte[][] records = { Pattern(700, 5), Array.Empty<byte>(), Pattern(10, 6) };
                GeosConvertFile.PutOnDisk(disk, Cvt("GONE", 1, Pattern(Block, 2), null, records));
                // 3 + 1 record blocks, the record list and the header block.
                Assert.That(GeosConvertFile.FreeBlocks(disk), Is.EqualTo(Empty1581Free - 6));
                File.WriteAllBytes(path, disk);

                Assert.That(GeosConvertFile.DeleteFromDiskFile(path, "GONE"), Is.True);

                byte[] after = File.ReadAllBytes(path);
                Assert.That(GeosConvertFile.FreeBlocks(after), Is.EqualTo(Empty1581Free));
                Assert.That(after[Offset1581(40, 3) + 2], Is.EqualTo(0), "entry empty");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>An image that has neither the length of a 1541 nor of a 1581 disk is refused.</summary>
        [Test]
        public void AnImageOfAnotherLength_IsRefused()
        {
            byte[] cvt = Cvt("ANY", 0, Pattern(Block, 1), Pattern(10, 1), null);

            InvalidDataException? error = Assert.Throws<InvalidDataException>(() => GeosConvertFile.PutOnDisk(new byte[175531], cvt));
            Assert.That(error!.Message, Does.Contain("175531"));
        }

        // ── Helpers ──

        // An empty 35-track disk: every sector free but track 18, one empty directory sector.
        private static byte[] EmptyDisk()
        {
            byte[] disk = new byte[174848];
            int bam = Offset(18, 0);
            disk[bam] = 18;
            disk[bam + 1] = 1;
            for (int track = 1; track <= 35; track++)
            {
                if (track == 18)
                {
                    continue;
                }
                int sectors = SectorsOn(track);
                disk[bam + (4 * track)] = (byte)sectors;
                for (int sector = 0; sector < sectors; sector++)
                {
                    disk[bam + (4 * track) + 1 + (sector >> 3)] |= (byte)(1 << (sector & 7));
                }
            }
            disk[Offset(18, 1) + 1] = 0xFF;
            return disk;
        }

        // An empty 1581 disk: every sector free but track 40, one empty directory sector 40/3.
        // Block map: 40/1 for tracks 1 to 40 and 40/2 for tracks 41 to 80, six bytes per track
        // from byte 16 (free count, five bytes of bits).
        private static byte[] Empty1581Disk()
        {
            byte[] disk = new byte[819200];
            for (int track = 1; track <= 80; track++)
            {
                if (track == 40)
                {
                    continue;
                }
                int entry = track <= 40 ? Offset1581(40, 1) + 16 + ((track - 1) * 6) : Offset1581(40, 2) + 16 + ((track - 41) * 6);
                disk[entry] = 40;
                for (int i = 1; i <= 5; i++)
                {
                    disk[entry + i] = 0xFF;
                }
            }
            disk[Offset1581(40, 3) + 1] = 0xFF;
            return disk;
        }

        // A convert file: entry block, header block, then data or a record list and records.
        private static byte[] Cvt(string name, byte structure, byte[] header, byte[]? data, byte[][]? records)
        {
            using MemoryStream cvt = new MemoryStream();
            byte[] first = new byte[Block];
            first[0] = 0x83;
            first[1] = 99;      // track and sector of the disk the file "came from": must not be used
            first[2] = 99;
            for (int i = 0; i < 16; i++)
            {
                first[3 + i] = i < name.Length ? (byte)name[i] : (byte)0xA0;
            }
            first[19] = 98;
            first[20] = 98;
            first[21] = structure;
            first[22] = 6;
            for (int i = 0; i < GeosConvertFile.Signature.Length; i++)
            {
                first[30 + i] = (byte)GeosConvertFile.Signature[i];
            }
            cvt.Write(first, 0, Block);
            cvt.Write(header, 0, Block);
            if (records == null)
            {
                cvt.Write(data!, 0, data!.Length);
                return cvt.ToArray();
            }
            byte[] list = new byte[Block];
            for (int i = 0; i < records.Length; i++)
            {
                if (records[i].Length == 0)
                {
                    list[(2 * i) + 1] = 0xFF;
                    continue;
                }
                int blocks = (records[i].Length + Block - 1) / Block;
                list[2 * i] = (byte)blocks;
                list[(2 * i) + 1] = (byte)(records[i].Length - ((blocks - 1) * Block) + 1);
            }
            cvt.Write(list, 0, Block);
            for (int i = 0; i < records.Length; i++)
            {
                cvt.Write(records[i], 0, records[i].Length);
                bool last = i == records.Length - 1;
                int rest = records[i].Length % Block;
                if (!last && rest != 0)
                {
                    cvt.Write(new byte[Block - rest], 0, Block - rest);
                }
            }
            return cvt.ToArray();
        }

        private static byte[] Pattern(int length, int seed)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)((i * 7) + seed + (i >> 8));
            }
            return data;
        }

        private static byte[] Chain(byte[] disk, int track, int sector)
        {
            using MemoryStream data = new MemoryStream();
            int guard = 0;
            while (track != 0 && guard++ < 700)
            {
                int at = Offset(track, sector);
                int next = disk[at];
                data.Write(disk, at + 2, next != 0 ? Block : disk[at + 1] - 1);
                track = next;
                sector = disk[at + 1];
            }
            return data.ToArray();
        }

        private static byte[] Chain1581(byte[] disk, int track, int sector)
        {
            using MemoryStream data = new MemoryStream();
            int guard = 0;
            while (track != 0 && guard++ < 3200)
            {
                int at = Offset1581(track, sector);
                int next = disk[at];
                data.Write(disk, at + 2, next != 0 ? Block : disk[at + 1] - 1);
                track = next;
                sector = disk[at + 1];
            }
            return data.ToArray();
        }

        private static byte[] Slice(byte[] data, int from, int count)
        {
            byte[] part = new byte[count];
            Array.Copy(data, from, part, 0, count);
            return part;
        }

        private static string NameAt(byte[] disk, int entry)
        {
            string name = string.Empty;
            for (int i = 0; i < 16 && disk[entry + 5 + i] != 0xA0; i++)
            {
                name += (char)disk[entry + 5 + i];
            }
            return name;
        }

        private static int SectorsOn(int track)
        {
            return track <= 17 ? 21 : track <= 24 ? 19 : track <= 30 ? 18 : 17;
        }

        private static int Offset1581(int track, int sector)
        {
            return (((track - 1) * 40) + sector) * 256;
        }

        private static int Offset(int track, int sector)
        {
            int sectors = 0;
            for (int t = 1; t < track; t++)
            {
                sectors += SectorsOn(t);
            }
            return (sectors + sector) * 256;
        }
    }
}
