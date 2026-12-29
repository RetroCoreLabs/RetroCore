//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The files on a Commodore disk image made of 256-byte sectors: the directory, the chains
    /// of blocks and the map of free blocks (BAM). Shared by the 1541/1571 image
    /// (<see cref="CbmDiskImage"/>) and the 1581 image (<see cref="D81DiskImage"/>), which only
    /// say where things are on their disk.
    /// </summary>
    /// <remarks>
    /// The layout is the one in Peter Schepers' D64, D71 and D81 documentation: a file is a
    /// chain of sectors whose first two bytes give the next track and sector (track 0: the last
    /// one, and the second byte is the index of its last used byte), and the directory is such a
    /// chain with eight entries of 32 bytes in each sector.
    ///
    /// Every change is done whole or not at all: when it cannot be finished, or cannot be
    /// written to the host file, the image is put back as it was.
    ///
    /// What scratch, rename, validate and format do to a disk was measured on 2026-12-28 with
    /// the real 1541, 1571 and 1581 ROMs (<c>BuiltInDriveCommandTests</c>).
    /// </remarks>
    public abstract class CbmSectorDiskImage : IWritableDiskImage
    {
        /// <summary>Bytes in one sector.</summary>
        protected const int SectorSize = 256;

        private const int SectorDataBytes = 254;    // a sector less the two link bytes
        private const int EntriesPerSector = 8;
        private const int EntrySize = 32;

        // Offsets in a directory entry.
        private const int EntryType = 2;
        private const int EntryTrack = 3;
        private const int EntrySector = 4;
        private const int EntryName = 5;
        private const int EntrySideTrack = 21;      // relative files: the first side sector
        private const int EntrySideSector = 22;
        private const int EntryBlocks = 30;

        // Bits of the type byte.
        private const int ClosedBit = 0x80;
        private const int LockedBit = 0x40;

        // The 1581's super side sector has $FE at offset 2 and from offset 3 on the first side
        // sector of up to 126 groups (D81 documentation).
        private const byte SuperSideSectorMark = 0xFE;
        private const int SuperSideSectorGroups = 126;

        private readonly string? _backingPath;

        /// <summary>Holds an image.</summary>
        /// <param name="data">The bytes; used as they are, not copied.</param>
        /// <param name="backingPath">The host file every change is written to, or <c>null</c> for memory only.</param>
        protected CbmSectorDiskImage(byte[] data, string? backingPath)
        {
            Data = data;
            _backingPath = backingPath;
        }

        /// <summary>The host file the image is kept in, or <c>null</c> for an image that lives in memory only.</summary>
        public string? BackingPath => _backingPath;

        /// <inheritdoc/>
        public abstract string DiskName { get; }

        /// <inheritdoc/>
        public abstract string DiskId { get; }

        /// <inheritdoc/>
        public abstract string DosType { get; }

        /// <summary>
        /// True when the disk must be treated as write protected, for example because its host
        /// file is marked read-only.
        /// </summary>
        public abstract bool IsReadOnly { get; }

        /// <inheritdoc/>
        public int BlocksFree
        {
            get
            {
                int free = 0;
                for (int track = 1; track <= BamTracks; track++)
                {
                    if (track != DirectoryTrack)
                    {
                        // The directory track is not counted (measured: 664 on an empty 1541 disk).
                        free += Data[FreeCountOffset(track)];
                    }
                }
                return free;
            }
        }

        /// <summary>The bytes of the image.</summary>
        protected byte[] Data { get; }

        /// <summary>The track with the directory.</summary>
        protected abstract int DirectoryTrack { get; }

        /// <summary>The first sector of the directory on a formatted disk.</summary>
        protected abstract int FirstDirectorySector { get; }

        /// <summary>How many sectors further the DOS looks for the next directory sector.</summary>
        protected abstract int DirectoryInterleave { get; }

        /// <summary>The number of tracks in the image.</summary>
        protected abstract int ImageTracks { get; }

        /// <summary>The number of tracks the map of free blocks covers.</summary>
        protected abstract int BamTracks { get; }

        /// <inheritdoc/>
        public IReadOnlyList<CbmFileEntry> Directory()
        {
            List<int> slots = DirectorySlots(out _, out _);
            List<CbmFileEntry> entries = new List<CbmFileEntry>(slots.Count);
            for (int i = 0; i < slots.Count; i++)
            {
                if (Data[slots[i] + EntryType] != 0)
                {
                    entries.Add(EntryAt(slots[i]));
                }
            }
            return entries;
        }

        /// <inheritdoc/>
        public CbmFileEntry? FindFile(string pattern)
        {
            int slot = FindSlot(pattern);
            return slot < 0 ? null : EntryAt(slot);
        }

        /// <inheritdoc/>
        public byte[]? ReadFile(string name)
        {
            int slot = FindSlot(name);
            return slot < 0 ? null : ReadChain(Data[slot + EntryTrack], Data[slot + EntrySector]);
        }

        /// <inheritdoc/>
        public bool WriteFile(string name, byte[] fileData, CbmFileType type = CbmFileType.PRG)
        {
            if (string.IsNullOrEmpty(name) || fileData == null || fileData.Length == 0)
            {
                return false;
            }
            byte[] before = (byte[])Data.Clone();
            int slot = FindExactSlot(name);

            // The new blocks are taken before the old ones are given back, as the ROM does, so
            // a file that is replaced must fit beside its old version.
            if (!WriteChain(fileData, out int track, out int sector, out int blocks))
            {
                Restore(before);
                return false;
            }
            if (slot >= 0)
            {
                FreeFile(slot);
            }
            else if (!TakeFreeSlot(out slot))
            {
                Restore(before);
                return false;
            }
            FillSlot(slot, name, type, track, sector, blocks);
            return Commit(before);
        }

        /// <inheritdoc/>
        public bool AppendFile(string name, byte[] moreData)
        {
            int slot = FindExactSlot(name);
            if (slot < 0 || moreData == null)
            {
                return false;
            }
            CbmFileEntry entry = EntryAt(slot);
            byte[] old = ReadChain(entry.StartTrack, entry.StartSector);
            byte[] all = new byte[old.Length + moreData.Length];
            Array.Copy(old, all, old.Length);
            Array.Copy(moreData, 0, all, old.Length, moreData.Length);

            // Here the old blocks are given back first: the ROM goes on in the last block of
            // the file, so appending needs room for the new bytes only.
            byte[] before = (byte[])Data.Clone();
            FreeFile(slot);
            if (!WriteChain(all, out int track, out int sector, out int blocks))
            {
                Restore(before);
                return false;
            }
            FillSlot(slot, entry.Name, entry.Type, track, sector, blocks);
            return Commit(before);
        }

        /// <inheritdoc/>
        public int Scratch(string pattern, CbmFileType? type = null)
        {
            byte[] before = (byte[])Data.Clone();
            List<int> slots = DirectorySlots(out _, out _);
            int count = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                int slot = slots[i];
                if (Data[slot + EntryType] == 0)
                {
                    continue;
                }
                CbmFileEntry entry = EntryAt(slot);
                if (entry.Locked || (type != null && entry.Type != type) || !CbmFileName.Matches(entry.Name, pattern))
                {
                    continue;
                }
                if (entry.Closed)
                {
                    // The blocks of a file that was never closed stay taken until the disk is
                    // validated (measured on the 1541 ROM): its chain has no end.
                    FreeFile(slot);
                }
                Data[slot + EntryType] = 0;
                count++;
            }
            return count == 0 || Commit(before) ? count : -1;
        }

        /// <inheritdoc/>
        public bool Rename(string oldName, string newName)
        {
            int slot = FindExactSlot(oldName);
            if (slot < 0 || string.IsNullOrEmpty(newName))
            {
                return false;
            }
            byte[] before = (byte[])Data.Clone();
            WriteName(slot + EntryName, newName);
            return Commit(before);
        }

        /// <inheritdoc/>
        public bool Validate(out int track, out int sector)
        {
            byte[] before = (byte[])Data.Clone();
            if (!RebuildFreeMap(out track, out sector))
            {
                Restore(before);
                return false;
            }
            return Commit(before);
        }

        /// <inheritdoc/>
        public bool Format(string name, string? id)
        {
            byte[] before = (byte[])Data.Clone();
            string newId = id ?? DiskId;
            // A one-character ID gets a zero byte behind it (measured: N:X,Y gives $59 $00).
            newId = (newId + "\0\0").Substring(0, 2);
            WriteEmptyDisk(CbmFileName.Shorten(name), newId, id != null);
            return Commit(before);
        }

        /// <summary>
        /// Works out from the directory which sectors are in use and writes the BAM again. Files
        /// that were never closed are taken out of the directory.
        /// </summary>
        /// <param name="track">Where a broken file was found, else 0.</param>
        /// <param name="sector">The sector of it.</param>
        /// <returns><c>false</c> when a file is broken; the caller then puts the image back.</returns>
        protected bool RebuildFreeMap(out int track, out int sector)
        {
            bool[] used = new bool[Data.Length / SectorSize];
            MarkSystemSectors(used);

            List<int> slots = DirectorySlots(out _, out _);
            for (int i = 0; i < slots.Count; i += EntriesPerSector)
            {
                used[slots[i] / SectorSize] = true;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                int slot = slots[i];
                if (Data[slot + EntryType] == 0)
                {
                    continue;
                }
                if ((Data[slot + EntryType] & ClosedBit) == 0)
                {
                    // Never closed: validate takes it off the disk (measured on the 1541 ROM).
                    Data[slot + EntryType] = 0;
                    continue;
                }
                if (!MarkFile(slot, used, out track, out sector))
                {
                    return false;
                }
            }

            for (int t = 1; t <= BamTracks; t++)
            {
                int count = 0;
                int bitmap = BitmapOffset(t);
                int sectors = SectorsOnImageTrack(t);
                Array.Clear(Data, bitmap, (sectors + 7) / 8);
                for (int s = 0; s < sectors; s++)
                {
                    if (!used[Offset(t, s) / SectorSize])
                    {
                        Data[bitmap + (s >> 3)] |= (byte)(1 << (s & 7));
                        count++;
                    }
                }
                Data[FreeCountOffset(t)] = (byte)count;
            }
            track = 0;
            sector = 0;
            return true;
        }

        /// <summary>The number of sectors on a track of this image.</summary>
        /// <param name="track">1-based track number of the image.</param>
        /// <returns>The number of 256-byte sectors.</returns>
        public abstract int SectorsOnImageTrack(int track);

        /// <summary>Byte offset of a sector in the image.</summary>
        /// <param name="track">1-based track.</param>
        /// <param name="sector">0-based sector.</param>
        /// <returns>The offset of the sector's first byte.</returns>
        protected abstract int Offset(int track, int sector);

        /// <summary>Where the number of free sectors of a track is kept.</summary>
        /// <param name="track">1-based track, up to <see cref="BamTracks"/>.</param>
        /// <returns>The offset in the image.</returns>
        protected abstract int FreeCountOffset(int track);

        /// <summary>Where the bits of a track's sectors start (bit 0 = sector 0, 1 = free).</summary>
        /// <param name="track">1-based track, up to <see cref="BamTracks"/>.</param>
        /// <returns>The offset in the image.</returns>
        protected abstract int BitmapOffset(int track);

        /// <summary>
        /// Marks the sectors that belong to the disk itself (header, BAM), without the directory.
        /// </summary>
        /// <param name="used">One flag for each sector of the image, in image order.</param>
        protected abstract void MarkSystemSectors(bool[] used);

        /// <summary>Whether files may be put on a track.</summary>
        /// <param name="track">1-based track.</param>
        /// <returns><c>false</c> for a track kept for the disk's own data.</returns>
        protected abstract bool IsFileTrack(int track);

        /// <summary>Makes the disk an empty one, as the drive's NEW command does.</summary>
        /// <param name="name">The disk name, 16 characters at most.</param>
        /// <param name="id">The two characters of the ID.</param>
        /// <param name="wholeDisk">
        /// <c>true</c> for a format of every track, which wipes the old files; <c>false</c> to
        /// write only a new BAM and an empty directory.
        /// </param>
        protected abstract void WriteEmptyDisk(string name, string id, bool wholeDisk);

        /// <summary>Writes a name of 16 bytes, filled up with <c>$A0</c>.</summary>
        /// <param name="offset">Where in the image.</param>
        /// <param name="name">The name; characters after the 16th are left out.</param>
        protected void WriteName(int offset, string name)
        {
            for (int i = 0; i < CbmFileName.MaxLength; i++)
            {
                Data[offset + i] = i < name.Length ? (byte)name[i] : PetsciiHelper.ShiftedSpace;
            }
        }

        // Writes the change to the host file; when that fails the image is put back, so what
        // the drive says ("not written") and what is in memory are the same.
        private bool Commit(byte[] before)
        {
            if (string.IsNullOrEmpty(_backingPath))
            {
                return true;
            }
            try
            {
                File.WriteAllBytes(_backingPath, Data);
                return true;
            }
            catch (IOException)
            {
                Restore(before);
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                Restore(before);
                return false;
            }
        }

        private void Restore(byte[] before)
        {
            Array.Copy(before, Data, Data.Length);
        }

        private bool IsOnDisk(int track, int sector)
        {
            return track >= 1 && track <= ImageTracks && sector >= 0 && sector < SectorsOnImageTrack(track);
        }

        // The offsets of all entries of the directory, eight for each of its sectors, and the
        // place of its last sector. The chain starts where the first two bytes of the disk's
        // header sector say; a disk with nothing there starts at the usual place.
        private List<int> DirectorySlots(out int lastTrack, out int lastSector)
        {
            List<int> slots = new List<int>();
            int header = Offset(DirectoryTrack, 0);
            int track = Data[header];
            int sector = Data[header + 1];
            if (track == 0)
            {
                track = DirectoryTrack;
                sector = FirstDirectorySector;
            }
            lastTrack = 0;
            lastSector = 0;

            // A chain that runs in a circle ends at the first sector seen twice.
            bool[] seen = new bool[Data.Length / SectorSize];
            while (IsOnDisk(track, sector) && !seen[Offset(track, sector) / SectorSize])
            {
                int offset = Offset(track, sector);
                seen[offset / SectorSize] = true;
                for (int e = 0; e < EntriesPerSector; e++)
                {
                    slots.Add(offset + e * EntrySize);
                }
                lastTrack = track;
                lastSector = sector;
                track = Data[offset];
                sector = Data[offset + 1];
            }
            return slots;
        }

        private CbmFileEntry EntryAt(int slot)
        {
            byte type = Data[slot + EntryType];
            return new CbmFileEntry(
                PetsciiHelper.FromField(Data, slot + EntryName, CbmFileName.MaxLength),
                (CbmFileType)(type & 0x0F),
                Data[slot + EntryBlocks] | (Data[slot + EntryBlocks + 1] << 8),
                Data[slot + EntryTrack],
                Data[slot + EntrySector],
                (type & LockedBit) != 0,
                (type & ClosedBit) != 0);
        }

        private int FindSlot(string pattern)
        {
            List<int> slots = DirectorySlots(out _, out _);
            for (int i = 0; i < slots.Count; i++)
            {
                if (Data[slots[i] + EntryType] != 0 && CbmFileName.Matches(EntryAt(slots[i]).Name, pattern))
                {
                    return slots[i];
                }
            }
            return -1;
        }

        // The entry with exactly this name: * and ? are plain characters here, so writing or
        // renaming can never hit another file than the one meant.
        private int FindExactSlot(string name)
        {
            string wanted = CbmFileName.Shorten(name);
            List<int> slots = DirectorySlots(out _, out _);
            for (int i = 0; i < slots.Count; i++)
            {
                if (Data[slots[i] + EntryType] != 0
                    && string.Equals(EntryAt(slots[i]).Name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return slots[i];
                }
            }
            return -1;
        }

        // An entry not in use. A full directory gets one more sector on its own track; the
        // first free one is looked for some sectors further on, as the DOS does.
        private bool TakeFreeSlot(out int slot)
        {
            List<int> slots = DirectorySlots(out int lastTrack, out int lastSector);
            for (int i = 0; i < slots.Count; i++)
            {
                if (Data[slots[i] + EntryType] == 0)
                {
                    slot = slots[i];
                    return true;
                }
            }

            slot = -1;
            if (lastTrack != DirectoryTrack)
            {
                return false;
            }
            int sectors = SectorsOnImageTrack(DirectoryTrack);
            for (int i = 0; i < sectors; i++)
            {
                int sector = (lastSector + DirectoryInterleave + i) % sectors;
                if (IsFree(DirectoryTrack, sector))
                {
                    TakeSector(DirectoryTrack, sector);
                    int last = Offset(lastTrack, lastSector);
                    Data[last] = (byte)DirectoryTrack;
                    Data[last + 1] = (byte)sector;
                    slot = Offset(DirectoryTrack, sector);
                    Array.Clear(Data, slot, SectorSize);
                    Data[slot + 1] = 0xFF;
                    return true;
                }
            }
            return false;
        }

        private void FillSlot(int slot, string name, CbmFileType type, int track, int sector, int blocks)
        {
            // Bytes 0 and 1 are the directory's own link in the first entry of a sector. The
            // rest is cleared: an entry used before may hold a side sector or a date.
            Array.Clear(Data, slot + EntryType, EntrySize - EntryType);
            Data[slot + EntryType] = (byte)(ClosedBit | (int)type);
            Data[slot + EntryTrack] = (byte)track;
            Data[slot + EntrySector] = (byte)sector;
            WriteName(slot + EntryName, name);
            Data[slot + EntryBlocks] = (byte)blocks;
            Data[slot + EntryBlocks + 1] = (byte)(blocks >> 8);
        }

        private byte[] ReadChain(int track, int sector)
        {
            List<byte> bytes = new List<byte>();
            bool[] seen = new bool[Data.Length / SectorSize];
            while (IsOnDisk(track, sector) && !seen[Offset(track, sector) / SectorSize])
            {
                int offset = Offset(track, sector);
                seen[offset / SectorSize] = true;
                track = Data[offset];
                sector = Data[offset + 1];
                int last = track == 0 ? sector : SectorSize - 1;
                for (int i = 2; i <= last; i++)
                {
                    bytes.Add(Data[offset + i]);
                }
            }
            return bytes.ToArray();
        }

        // Puts bytes on free sectors as a chain. False when the disk has not enough of them;
        // the caller then puts the image back.
        private bool WriteChain(byte[] bytes, out int firstTrack, out int firstSector, out int blocks)
        {
            blocks = (bytes.Length + SectorDataBytes - 1) / SectorDataBytes;
            firstTrack = 0;
            firstSector = 0;
            int previous = -1;
            for (int b = 0; b < blocks; b++)
            {
                if (!TakeNextFreeSector(out int track, out int sector))
                {
                    return false;
                }
                if (previous < 0)
                {
                    firstTrack = track;
                    firstSector = sector;
                }
                else
                {
                    Data[previous] = (byte)track;
                    Data[previous + 1] = (byte)sector;
                }

                int offset = Offset(track, sector);
                int start = b * SectorDataBytes;
                int count = Math.Min(SectorDataBytes, bytes.Length - start);
                Array.Clear(Data, offset, SectorSize);
                Data[offset + 1] = (byte)(count + 1);   // the last used byte, when no sector follows
                Array.Copy(bytes, start, Data, offset + 2, count);
                previous = offset;
            }
            return true;
        }

        private bool TakeNextFreeSector(out int track, out int sector)
        {
            for (track = 1; track <= BamTracks; track++)
            {
                if (!IsFileTrack(track) || Data[FreeCountOffset(track)] == 0)
                {
                    continue;
                }
                int sectors = SectorsOnImageTrack(track);
                for (sector = 0; sector < sectors; sector++)
                {
                    if (IsFree(track, sector))
                    {
                        TakeSector(track, sector);
                        return true;
                    }
                }
            }
            track = 0;
            sector = 0;
            return false;
        }

        private bool IsFree(int track, int sector)
        {
            return (Data[BitmapOffset(track) + (sector >> 3)] & (1 << (sector & 7))) != 0;
        }

        private void TakeSector(int track, int sector)
        {
            Data[BitmapOffset(track) + (sector >> 3)] &= (byte)~(1 << (sector & 7));
            Data[FreeCountOffset(track)]--;
        }

        // Gives the sectors of an entry back to the BAM: its chain, and for a relative file its
        // side sectors. A chain that is broken is freed as far as it can be followed.
        private void FreeFile(int slot)
        {
            bool[] used = new bool[Data.Length / SectorSize];
            MarkFile(slot, used, out _, out _);
            for (int track = 1; track <= BamTracks; track++)
            {
                int sectors = SectorsOnImageTrack(track);
                for (int sector = 0; sector < sectors; sector++)
                {
                    if (used[Offset(track, sector) / SectorSize] && !IsFree(track, sector))
                    {
                        Data[BitmapOffset(track) + (sector >> 3)] |= (byte)(1 << (sector & 7));
                        Data[FreeCountOffset(track)]++;
                    }
                }
            }
        }

        // Marks every sector that belongs to an entry. False when a chain leaves the disk or
        // runs into a sector that is marked already; track and sector then say where.
        private bool MarkFile(int slot, bool[] used, out int track, out int sector)
        {
            CbmFileType type = (CbmFileType)(Data[slot + EntryType] & 0x0F);
            track = Data[slot + EntryTrack];
            sector = Data[slot + EntrySector];
            if (type == CbmFileType.CBM)
            {
                // A 1581 partition is a run of sectors one after the other, not a chain
                // (measured: scratch gives all of them back, validate keeps them).
                int first = IsOnDisk(track, sector) ? Offset(track, sector) / SectorSize : used.Length;
                int count = Data[slot + EntryBlocks] | (Data[slot + EntryBlocks + 1] << 8);
                for (int i = first; i < first + count; i++)
                {
                    if (i >= used.Length || used[i])
                    {
                        return false;
                    }
                    used[i] = true;
                }
                return true;
            }
            if (track != 0 && !MarkChain(used, ref track, ref sector))
            {
                return false;
            }
            if (type != CbmFileType.REL)
            {
                return true;
            }

            track = Data[slot + EntrySideTrack];
            sector = Data[slot + EntrySideSector];
            if (track == 0)
            {
                return true;
            }
            if (!IsOnDisk(track, sector))
            {
                return false;
            }
            int side = Offset(track, sector);
            if (Data[side + 2] != SuperSideSectorMark)
            {
                return MarkChain(used, ref track, ref sector);
            }

            // Whether the groups are also linked to each other is not known here, so a group
            // whose first sector is marked already is taken as done.
            used[side / SectorSize] = true;
            for (int i = 0; i < SuperSideSectorGroups; i++)
            {
                track = Data[side + 3 + i * 2];
                sector = Data[side + 4 + i * 2];
                if (track == 0)
                {
                    break;
                }
                bool done = IsOnDisk(track, sector) && used[Offset(track, sector) / SectorSize];
                if (!done && !MarkChain(used, ref track, ref sector))
                {
                    return false;
                }
            }
            return true;
        }

        private bool MarkChain(bool[] used, ref int track, ref int sector)
        {
            while (track != 0)
            {
                if (!IsOnDisk(track, sector) || used[Offset(track, sector) / SectorSize])
                {
                    return false;
                }
                int offset = Offset(track, sector);
                used[offset / SectorSize] = true;
                track = Data[offset];
                sector = Data[offset + 1];
            }
            return true;
        }
    }
}
