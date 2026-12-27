//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Puts a GEOS file that is kept in "convert" form (a <c>.CVT</c> file) onto a 1541 or 1581
    /// disk image as the GEOS file it stands for, and deletes a GEOS file from such an image. Test
    /// helper: it works on the bytes of a disk image copy, never on an original.
    /// </summary>
    /// <remarks>
    /// <para><b>The convert form</b>, as measured 2026-12-26 on four files (a GEOBOOT128 of
    /// 38228 data bytes whose length and first 259 bytes are those of the file on the GEOS 128
    /// system disk, and two CONFIGURE files whose record lists add up to the file length to the
    /// byte). The file is a row of 254-byte blocks, the data part of a disk sector each:</para>
    /// <para>Block 1: bytes 0 to 29 are bytes 2 to 31 of the file's directory entry (file type,
    /// track and sector of the first block, 16 name bytes, track and sector of the GEOS header
    /// block, GEOS structure, GEOS type, date, size in blocks); from byte 30 the text
    /// "PRG formatted GEOS file V1.0"; the rest zero.</para>
    /// <para>Block 2: the GEOS header block (icon, class name and so on), bytes 2 to 255 of its
    /// sector.</para>
    /// <para>A file in one piece (structure 0): the data follows, the last block as long as the
    /// data is.</para>
    /// <para>A file made of records (structure 1, VLIR): block 3 is the record list, two bytes
    /// per record: the number of blocks of the record and the value of byte 1 of its last
    /// sector (the number of data bytes in it plus 1); 00 FF is a record with nothing in it, 00
    /// 00 ends the list. The records' blocks follow in list order, every block 254 bytes but
    /// the very last of the file.</para>
    /// <para><b>On the disk</b> (1541 user's guide, "Directory format" and "BAM format"; GEOS
    /// source inc/const.inc OFF_GHDR_PTR, OFF_DE_TR_SC): the header block and a record list
    /// are sectors whose first two bytes are 00 FF; a record list holds the track and sector of
    /// each record's first block. The track and sector numbers in the convert file are those of
    /// the disk the file once came from and are replaced by the ones given out here.</para>
    /// <para>Free sectors are taken in rising order from track 1, the directory track left out.
    /// GEOS itself spreads a file's blocks out for speed; any chain is a valid file.</para>
    /// <para><b>The two kinds of disk</b> are told apart by the length of the image. 1541 (174848
    /// bytes): 35 tracks of 21 to 17 sectors, block map in track 18 sector 0 with four bytes per
    /// track from byte 4 (the free count and three bytes of bits), directory from 18/1 (1541
    /// user's guide). 1581 (819200 bytes): 80 tracks of 40 sectors, system track 40 with the
    /// directory from sector 3 (1581 DOS source, equate.src: systrack, sysdirsec), block map in
    /// 40/1 for tracks 1 to 40 and 40/2 for tracks 41 to 80, six bytes per track from byte 16
    /// (the free count and five bytes of bits; layout as written down in
    /// Devices/RetroCore.Devices.IEC/src/D81DiskImage.cs). On both a set bit is a free sector
    /// and sector 0 is bit 0 of the first byte (1581 DOS source, frets.src: bmask).</para>
    /// </remarks>
    internal static class GeosConvertFile
    {
        // ── Constants ──

        /// <summary>The text every convert file of this form holds from byte 30 of block 1.</summary>
        public const string Signature = "PRG formatted GEOS file V1.0";

        private const int BlockData = 254;
        private const int SectorSize = 256;
        private const int EntryBytes = 30;
        private const int SignatureOffset = 30;
        private const int D64Bytes = 174848;
        private const int D81Bytes = 819200;
        private const int D81SectorsPerTrack = 40;
        private const int EntrySize = 32;
        private const int EntriesPerSector = 8;

        // Places in the 30 entry bytes (entry byte 2 on): type, first block, name, header
        // block, GEOS structure.
        private const int EntFirstTrack = 1;
        private const int EntName = 3;
        private const int NameLength = 16;
        private const int EntHeaderTrack = 19;
        private const int EntStructure = 21;
        private const byte StructureRecords = 1;
        private const byte NamePadding = 0xA0;

        // ── Public methods ──

        /// <summary>
        /// Puts a convert file onto a disk image file. A file of the same name already on the
        /// disk is deleted first and the new one takes its place in the directory.
        /// </summary>
        /// <param name="diskPath">Full path of the D64 or D81 file to change (a copy).</param>
        /// <param name="cvtPath">Full path of the convert file.</param>
        public static void PutOnDiskFile(string diskPath, string cvtPath)
        {
            byte[] disk = File.ReadAllBytes(diskPath);
            PutOnDisk(disk, File.ReadAllBytes(cvtPath));
            File.WriteAllBytes(diskPath, disk);
        }

        /// <summary>
        /// Deletes a GEOS file from a disk image file and frees its blocks.
        /// </summary>
        /// <param name="diskPath">Full path of the D64 or D81 file to change (a copy).</param>
        /// <param name="name">The file name.</param>
        /// <returns>True when the file was there.</returns>
        public static bool DeleteFromDiskFile(string diskPath, string name)
        {
            byte[] disk = File.ReadAllBytes(diskPath);
            byte[] padded = new byte[NameLength];
            for (int i = 0; i < NameLength; i++)
            {
                padded[i] = i < name.Length ? (byte)name[i] : NamePadding;
            }
            int entry = FindEntry(disk, padded, 0);
            if (entry < 0)
            {
                return false;
            }
            DeleteEntry(disk, entry);
            File.WriteAllBytes(diskPath, disk);
            return true;
        }

        /// <summary>
        /// Puts a convert file onto a disk image held in memory. A file of the same name
        /// already on the disk is deleted first and the new one takes its place in the
        /// directory; otherwise the first empty directory entry is used.
        /// </summary>
        /// <param name="disk">The bytes of a 1541 or 1581 disk image; changed in place.</param>
        /// <param name="cvt">The bytes of the convert file.</param>
        /// <exception cref="InvalidDataException">
        /// The convert file has not the form described on the class, or the disk has no room.
        /// Nothing is said about the state of <paramref name="disk"/> after that.
        /// </exception>
        public static void PutOnDisk(byte[] disk, byte[] cvt)
        {
            if (disk.Length != D64Bytes && disk.Length != D81Bytes)
            {
                throw new InvalidDataException("neither a 1541 image (" + D64Bytes + " bytes) nor a 1581 image (" + D81Bytes + " bytes): " + disk.Length + " bytes");
            }
            if (cvt.Length < 2 * BlockData)
            {
                throw new InvalidDataException("convert file too short: " + cvt.Length + " bytes");
            }
            for (int i = 0; i < Signature.Length; i++)
            {
                if (cvt[SignatureOffset + i] != (byte)Signature[i])
                {
                    throw new InvalidDataException("convert file without the text \"" + Signature + "\" at byte 30");
                }
            }

            int slot = FindEntry(disk, cvt, EntName);
            if (slot >= 0)
            {
                DeleteEntry(disk, slot);
            }
            else
            {
                slot = FindEmptyEntry(disk);
                if (slot < 0)
                {
                    throw new InvalidDataException("no empty directory entry on the disk");
                }
            }

            // The GEOS header block.
            int header = TakeSector(disk);
            WriteSector(disk, header, 0x00, 0xFF, cvt, BlockData, BlockData);

            int first;
            if (cvt[EntStructure] == StructureRecords)
            {
                first = PutRecords(disk, cvt);
            }
            else
            {
                first = PutChain(disk, cvt, 2 * BlockData, cvt.Length - (2 * BlockData));
            }

            Array.Copy(cvt, 0, disk, slot + 2, EntryBytes);
            disk[slot + 2 + EntFirstTrack] = TrackOf(first);
            disk[slot + 2 + EntFirstTrack + 1] = SectorOf(first);
            disk[slot + 2 + EntHeaderTrack] = TrackOf(header);
            disk[slot + 2 + EntHeaderTrack + 1] = SectorOf(header);
        }

        /// <summary>Gives the number of free blocks the disk's block map counts.</summary>
        /// <param name="disk">The bytes of a 1541 or 1581 disk image.</param>
        /// <returns>The sum of the free counts of all tracks but the directory track.</returns>
        public static int FreeBlocks(byte[] disk)
        {
            int free = 0;
            for (int track = 1; track <= Tracks(disk); track++)
            {
                if (track != DirectoryTrack(disk))
                {
                    free += disk[MapEntry(disk, track)];
                }
            }
            return free;
        }

        // ── Private methods ──

        // The record list and the records. Returns the list's sector (track * 256 + sector).
        private static int PutRecords(byte[] disk, byte[] cvt)
        {
            if (cvt.Length < 3 * BlockData)
            {
                throw new InvalidDataException("convert file of a file with records has no record list");
            }
            int listAt = 2 * BlockData;
            byte[] list = new byte[BlockData];
            int at = 3 * BlockData;
            bool ended = false;
            for (int i = 0; i < BlockData; i += 2)
            {
                int blocks = cvt[listAt + i];
                int lastByte = cvt[listAt + i + 1];
                if (ended || blocks == 0)
                {
                    // 00 00 ends the list, 00 FF is a record with nothing in it: both stay
                    // as they are.
                    list[i] = 0;
                    list[i + 1] = (byte)lastByte;
                    ended = ended || lastByte == 0;
                    continue;
                }
                if (lastByte < 2)
                {
                    throw new InvalidDataException("record " + (i / 2) + ": last block with no data");
                }
                int length = ((blocks - 1) * BlockData) + (lastByte - 1);
                if (at + length > cvt.Length)
                {
                    throw new InvalidDataException("record " + (i / 2) + " goes past the end of the convert file");
                }
                int firstBlock = PutChain(disk, cvt, at, length);
                list[i] = TrackOf(firstBlock);
                list[i + 1] = SectorOf(firstBlock);
                at += blocks * BlockData;
            }
            int listSector = TakeSector(disk);
            WriteSector(disk, listSector, 0x00, 0xFF, list, 0, BlockData);
            return listSector;
        }

        // Writes length bytes as a chain of sectors and gives the first one.
        private static int PutChain(byte[] disk, byte[] data, int from, int length)
        {
            if (length <= 0)
            {
                throw new InvalidDataException("a file or record with no data");
            }
            int blocks = (length + BlockData - 1) / BlockData;
            int[] sectors = new int[blocks];
            for (int i = 0; i < blocks; i++)
            {
                sectors[i] = TakeSector(disk);
            }
            for (int i = 0; i < blocks; i++)
            {
                int count = Math.Min(BlockData, length - (i * BlockData));
                if (i + 1 < blocks)
                {
                    WriteSector(disk, sectors[i], TrackOf(sectors[i + 1]), SectorOf(sectors[i + 1]), data, from + (i * BlockData), count);
                }
                else
                {
                    // Last block: track 0, and byte 1 names the last byte used.
                    WriteSector(disk, sectors[i], 0x00, (byte)(count + 1), data, from + (i * BlockData), count);
                }
            }
            return sectors[0];
        }

        private static void WriteSector(byte[] disk, int place, byte b0, byte b1, byte[] data, int from, int count)
        {
            int at = Offset(disk, TrackOf(place), SectorOf(place));
            Array.Clear(disk, at, SectorSize);
            disk[at] = b0;
            disk[at + 1] = b1;
            Array.Copy(data, from, disk, at + 2, count);
        }

        // Frees every block of the file of a directory entry and empties the entry.
        private static void DeleteEntry(byte[] disk, int entry)
        {
            int e = entry + 2;
            if (disk[e + EntHeaderTrack] != 0)
            {
                FreeSector(disk, disk[e + EntHeaderTrack], disk[e + EntHeaderTrack + 1]);
            }
            int track = disk[e + EntFirstTrack];
            int sector = disk[e + EntFirstTrack + 1];
            if (disk[e + EntStructure] == StructureRecords && track != 0)
            {
                int list = Offset(disk, track, sector);
                for (int i = 2; i < SectorSize; i += 2)
                {
                    if (disk[list + i] != 0)
                    {
                        FreeChain(disk, disk[list + i], disk[list + i + 1]);
                    }
                }
                FreeSector(disk, track, sector);
            }
            else
            {
                FreeChain(disk, track, sector);
            }
            Array.Clear(disk, e, EntryBytes);
        }

        private static void FreeChain(byte[] disk, int track, int sector)
        {
            int guard = 0;
            while (track != 0 && guard++ < Tracks(disk) * D81SectorsPerTrack)
            {
                int at = Offset(disk, track, sector);
                int nextTrack = disk[at];
                int nextSector = disk[at + 1];
                FreeSector(disk, track, sector);
                track = nextTrack;
                sector = nextSector;
            }
        }

        // The offset of the directory entry whose name is the 16 bytes at name[nameAt..], or -1.
        private static int FindEntry(byte[] disk, byte[] name, int nameAt)
        {
            int track = DirectoryTrack(disk);
            int sector = FirstDirectorySector(disk);
            int guard = 0;
            while (track != 0 && guard++ < D81SectorsPerTrack)
            {
                int at = Offset(disk, track, sector);
                for (int i = 0; i < EntriesPerSector; i++)
                {
                    int entry = at + (i * EntrySize);
                    if (disk[entry + 2] == 0)
                    {
                        continue;
                    }
                    bool same = true;
                    for (int k = 0; k < NameLength && same; k++)
                    {
                        same = disk[entry + 2 + EntName + k] == name[nameAt + k];
                    }
                    if (same)
                    {
                        return entry;
                    }
                }
                track = disk[at];
                sector = disk[at + 1];
            }
            return -1;
        }

        private static int FindEmptyEntry(byte[] disk)
        {
            int track = DirectoryTrack(disk);
            int sector = FirstDirectorySector(disk);
            int guard = 0;
            while (track != 0 && guard++ < D81SectorsPerTrack)
            {
                int at = Offset(disk, track, sector);
                for (int i = 0; i < EntriesPerSector; i++)
                {
                    if (disk[at + (i * EntrySize) + 2] == 0)
                    {
                        return at + (i * EntrySize);
                    }
                }
                track = disk[at];
                sector = disk[at + 1];
            }
            return -1;
        }

        // Takes the first free sector in rising order, the directory track left out. Returns
        // track * 256 + sector.
        private static int TakeSector(byte[] disk)
        {
            for (int track = 1; track <= Tracks(disk); track++)
            {
                int entry = MapEntry(disk, track);
                if (track == DirectoryTrack(disk) || disk[entry] == 0)
                {
                    continue;
                }
                for (int sector = 0; sector < SectorsOn(disk, track); sector++)
                {
                    int at = entry + 1 + (sector >> 3);
                    int bit = 1 << (sector & 7);
                    if ((disk[at] & bit) != 0)
                    {
                        disk[at] = (byte)(disk[at] & ~bit);
                        disk[entry]--;
                        return (track << 8) | sector;
                    }
                }
            }
            throw new InvalidDataException("the disk is full");
        }

        private static void FreeSector(byte[] disk, int track, int sector)
        {
            if (track < 1 || track > Tracks(disk) || sector >= SectorsOn(disk, track))
            {
                return;
            }
            int entry = MapEntry(disk, track);
            int at = entry + 1 + (sector >> 3);
            int bit = 1 << (sector & 7);
            if ((disk[at] & bit) == 0)
            {
                disk[at] = (byte)(disk[at] | bit);
                disk[entry]++;
            }
        }

        // The place of a track's entry in the block map: its free count, followed by the bytes
        // with one bit per sector (see "the two kinds of disk" on the class).
        private static int MapEntry(byte[] disk, int track)
        {
            if (!Is1581(disk))
            {
                return Offset(disk, 18, 0) + (4 * track);
            }
            return track <= 40
                ? Offset(disk, 40, 1) + 16 + ((track - 1) * 6)
                : Offset(disk, 40, 2) + 16 + ((track - 41) * 6);
        }

        private static bool Is1581(byte[] disk)
        {
            return disk.Length == D81Bytes;
        }

        private static int Tracks(byte[] disk)
        {
            return Is1581(disk) ? 80 : 35;
        }

        private static int DirectoryTrack(byte[] disk)
        {
            return Is1581(disk) ? 40 : 18;
        }

        private static int FirstDirectorySector(byte[] disk)
        {
            return Is1581(disk) ? 3 : 1;
        }

        private static byte TrackOf(int place)
        {
            return (byte)(place >> 8);
        }

        private static byte SectorOf(int place)
        {
            return (byte)(place & 0xFF);
        }

        // 1541 user's guide, "Block distribution by track"; a 1581 has 40 on every track.
        private static int SectorsOn(byte[] disk, int track)
        {
            if (Is1581(disk))
            {
                return D81SectorsPerTrack;
            }
            return track <= 17 ? 21 : track <= 24 ? 19 : track <= 30 ? 18 : 17;
        }

        private static int Offset(byte[] disk, int track, int sector)
        {
            int sectors = 0;
            for (int t = 1; t < track; t++)
            {
                sectors += SectorsOn(disk, t);
            }
            return (sectors + sector) * SectorSize;
        }
    }
}
