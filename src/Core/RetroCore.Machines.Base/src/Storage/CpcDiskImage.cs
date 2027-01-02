//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.Base.Storage
{
    /// <summary>
    /// A floppy disk in a <c>.dsk</c> file of the kind made for the Amstrad CPC and used for the Amstrad PCW and the
    /// ZX Spectrum +3 too: the tracks with the ID field, the two status bytes and the data of every sector.
    /// </summary>
    /// <remarks>
    /// <para><b>The two forms</b></para>
    /// Both start with a disk information block of 256 bytes, then one block for each track, side 0 before side 1 of
    /// the same cylinder. A track block is a track information block of 256 bytes and then the data of the sectors in
    /// the order of its sector information list.
    ///  - "MV - CPC" ("Disk image file format"): every track block has the size in bytes 32h-33h of the disk
    ///    information block, low byte first, and every sector of a track has the room of the track's sector size
    ///    (byte 14h of the track information block).
    ///  - "EXTENDED CPC DSK" ("Extended DSK image definition", Rev. 5, by Marco Vieth, Ulrich Doewich and Kevin
    ///    Thacker): from byte 34h one byte for each track, its size in units of 256 bytes, and 0 for a track that is not
    ///    formatted and has no block; bytes 6-7 of each entry of the sector information list give the length of that
    ///    sector's data.
    /// The track information block: "Track-Info\r\n", track number at 10h, side at 11h, sector size at 14h, number of
    /// sectors at 15h, gap 3 at 16h, filler byte at 17h, and from 18h eight bytes for each sector: C, H, R, N, status
    /// register 1, status register 2, and the two length bytes.
    /// <para><b>What is not built</b></para>
    ///  - A sector with several copies of its data ("weak/random sectors": a data length that is a multiple of the
    ///    sector's size). The first copy is given, every time.
    ///  - Formatting a track that needs more room than the file has for it. The file keeps its size, so a track that
    ///    is not formatted in an extended image, and a track that would be bigger than its block, cannot be formatted.
    ///  - The data rate and recording mode bytes (12h and 13h of the track information block) are not looked at.
    /// <para><b>Writing</b></para>
    /// The whole file is held in memory. A changed sector or track is also handed to the writer given at the start,
    /// piece by piece, so that the file on the computer follows at once.
    /// </remarks>
    public sealed class CpcDiskImage : IFloppyTrackDisk
    {
        // ── Fields ───────────────────────────────────────────────────────────────

        // The disk information block and each track information block are 256 bytes long.
        private const int BlockHeaderSize = 256;

        // Offsets in the disk information block.
        private const int CreatorAt = 0x22;      // "name of creator", 14 bytes
        private const int TrackCountAt = 0x30;
        private const int SideCountAt = 0x31;
        private const int TrackSizeAt = 0x32;
        private const int TrackSizeTableAt = 0x34;

        // Offsets in a track information block.
        private const int TrackNumberAt = 0x10;
        private const int SideNumberAt = 0x11;
        private const int SectorSizeAt = 0x14;
        private const int SectorCountAt = 0x15;
        private const int Gap3At = 0x16;
        private const int FillerAt = 0x17;
        private const int SectorListAt = 0x18;
        private const int SectorEntrySize = 8;

        // The sector information list fills the track information block from 18h: (256 - 24) / 8 entries.
        private const int MaxSectors = (BlockHeaderSize - SectorListAt) / SectorEntrySize;

        // "For 8k Sectors (N="6"), only 1800h bytes is stored" (Disk image file format).
        private const int StoredOfAnEightKSector = 0x1800;

        // Bits a sector loses when it is written: the checksum error, "no data" and the missing address mark of
        // status register 1; the deleted data mark, the checksum error and the missing data mark of status register 2
        // (uPD765 data sheet, NEC, December 1978, "Status Register Identification").
        private const byte Status1ErrorBits = 0x25;
        private const byte Status2MarkBits = 0x61;
        private const byte DeletedDataMark = 0x40;

        private static readonly byte[] s_trackTag = { (byte)'T', (byte)'r', (byte)'a', (byte)'c', (byte)'k', (byte)'-', (byte)'I', (byte)'n', (byte)'f', (byte)'o', 13, 10 };

        private readonly byte[] _file;
        private readonly ImageWriter? _write;
        private readonly bool _extended;
        private readonly int _cylinders;
        private readonly int _sides;

        // For each track block, in the order of the file: where it starts, how many bytes it has room for, and its
        // sectors. A start of -1 is a track without a block.
        private readonly int[] _blockStart;
        private readonly int[] _blockRoom;
        private readonly Track[] _tracks;

        // ── Constructor ──────────────────────────────────────────────────────────

        private CpcDiskImage(byte[] file, bool extended, bool writeProtected, ImageWriter? write)
        {
            _file = file;
            _extended = extended;
            _write = write;
            IsWriteProtected = writeProtected;
            _cylinders = file[TrackCountAt];
            _sides = file[SideCountAt] == 2 ? 2 : 1;

            int blocks = _cylinders * _sides;
            _blockStart = new int[blocks];
            _blockRoom = new int[blocks];
            _tracks = new Track[blocks];
            int at = BlockHeaderSize;
            int sameSize = file[TrackSizeAt] | (file[TrackSizeAt + 1] << 8);
            for (int i = 0; i < blocks; i++)
            {
                int size = sameSize;
                if (extended) size = TrackSizeTableAt + i < BlockHeaderSize ? file[TrackSizeTableAt + i] * 256 : 0;

                // A block that is cut off by the end of the file is taken as not there.
                if (size < BlockHeaderSize || at + size > file.Length)
                {
                    _blockStart[i] = -1;
                    _blockRoom[i] = 0;
                    _tracks[i] = new Track();
                    if (!extended) at += size;
                    continue;
                }

                _blockStart[i] = at;
                _blockRoom[i] = size;
                _tracks[i] = ReadTrack(at, size);
                at += size;
            }
        }

        // ── Delegates ────────────────────────────────────────────────────────────

        /// <summary>
        /// Takes a changed piece of the image file.
        /// </summary>
        /// <param name="position">
        /// Where the piece starts in the file.
        /// </param>
        /// <param name="data">
        /// The bytes of the piece.
        /// </param>
        public delegate void ImageWriter(long position, byte[] data);

        // ── Properties ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public int Cylinders => _cylinders;

        /// <inheritdoc/>
        public int Sides => _sides;

        /// <inheritdoc/>
        public bool IsWriteProtected { get; }

        /// <summary>
        /// Gets a value indicating whether the file is of the form "EXTENDED CPC DSK".
        /// </summary>
        public bool IsExtended => _extended;

        // ── Public methods ───────────────────────────────────────────────────────

        /// <summary>
        /// Says whether a file starts as a <c>.dsk</c> image of one of the two forms.
        /// </summary>
        /// <param name="start">
        /// The first bytes of the file, 256 or more.
        /// </param>
        /// <returns>
        /// <c>true</c> for "MV - CPC" and for "EXTENDED CPC DSK" at the start of the file.
        /// </returns>
        public static bool IsDiskImage(ReadOnlySpan<byte> start)
        {
            return start.Length >= BlockHeaderSize && (StartsWith(start, "MV - CPC") || StartsWith(start, "EXTENDED CPC DSK"));
        }

        /// <summary>
        /// Makes the file of a disk that was never formatted: every track has room for its sectors and lists none.
        /// </summary>
        /// <remarks>
        /// A file that is in a drive cannot grow, so the room for the sectors a FORMAT will put on each track is in
        /// the file from the start.
        /// </remarks>
        /// <param name="cylinders">
        /// The number of cylinders, 1 to 102 (the size table of the extended form has one byte for each track from
        /// 34h to the end of the 256-byte block, and a disk with two sides has two tracks on a cylinder).
        /// </param>
        /// <param name="sides">
        /// The number of sides, 1 or 2.
        /// </param>
        /// <param name="sectorsPerTrack">
        /// The number of sectors a track has room for, 1 to 29.
        /// </param>
        /// <param name="sizeCode">
        /// The size code N of those sectors: 128 bytes shifted left by N; 0 to 5.
        /// </param>
        /// <param name="extended">
        /// <c>true</c> for the form "EXTENDED CPC DSK", <c>false</c> for the form "MV - CPC".
        /// </param>
        /// <returns>
        /// The bytes of the file.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A number is outside its range, or a track would be bigger than the file form can say (FF00h bytes).
        /// </exception>
        public static byte[] NewUnformatted(int cylinders, int sides, int sectorsPerTrack, int sizeCode, bool extended)
        {
            if (sides < 1 || sides > 2) throw new ArgumentOutOfRangeException(nameof(sides));
            if (cylinders < 1 || cylinders * sides > BlockHeaderSize - TrackSizeTableAt) throw new ArgumentOutOfRangeException(nameof(cylinders));
            if (sectorsPerTrack < 1 || sectorsPerTrack > MaxSectors) throw new ArgumentOutOfRangeException(nameof(sectorsPerTrack));
            if (sizeCode < 0 || sizeCode > 5) throw new ArgumentOutOfRangeException(nameof(sizeCode));
            int room = BlockHeaderSize + (sectorsPerTrack * (128 << sizeCode));
            if (room > 0xFF00) throw new ArgumentOutOfRangeException(nameof(sectorsPerTrack));

            byte[] file = new byte[BlockHeaderSize + (cylinders * sides * room)];
            PutText(file, 0, extended ? "EXTENDED CPC DSK File\r\nDisk-Info\r\n" : "MV - CPCEMU Disk-File\r\nDisk-Info\r\n");
            PutText(file, CreatorAt, "RetroCore");
            file[TrackCountAt] = (byte)cylinders;
            file[SideCountAt] = (byte)sides;
            if (!extended)
            {
                file[TrackSizeAt] = (byte)room;
                file[TrackSizeAt + 1] = (byte)(room >> 8);
            }
            for (int i = 0; i < cylinders * sides; i++)
            {
                if (extended) file[TrackSizeTableAt + i] = (byte)(room >> 8);
                int start = BlockHeaderSize + (i * room);
                s_trackTag.CopyTo(file, start);
                file[start + TrackNumberAt] = (byte)(i / sides);
                file[start + SideNumberAt] = (byte)(i % sides);
                file[start + SectorSizeAt] = (byte)sizeCode;
            }
            return file;
        }

        /// <summary>
        /// Gives the kind of new disk a drive offers for a disk that was never formatted, in the form "MV - CPC":
        /// the storage slots make its file with <see cref="NewUnformatted"/>.
        /// </summary>
        /// <param name="id">
        /// The stable id a command names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="cylinders">
        /// The number of cylinders.
        /// </param>
        /// <param name="sides">
        /// The number of sides, 1 or 2.
        /// </param>
        /// <param name="sectorsPerTrack">
        /// The number of sectors a track has room for.
        /// </param>
        /// <param name="sizeCode">
        /// The size code N of those sectors: 128 bytes shifted left by N.
        /// </param>
        /// <returns>
        /// The kind, with the size of the file <see cref="NewUnformatted"/> makes from the same numbers.
        /// </returns>
        public static StorageImageSize UnformattedKind(string id, string displayName, int cylinders, int sides, int sectorsPerTrack, int sizeCode)
        {
            long bytes = BlockHeaderSize + ((long)cylinders * sides * (BlockHeaderSize + (sectorsPerTrack * (128L << sizeCode))));
            string option = cylinders.ToString(CultureInfo.InvariantCulture) + "," + sides.ToString(CultureInfo.InvariantCulture) + ","
                + sectorsPerTrack.ToString(CultureInfo.InvariantCulture) + "," + sizeCode.ToString(CultureInfo.InvariantCulture);
            return new StorageImageSize(id, displayName, bytes, ".dsk", false, StorageImageSize.DskContainerMaker, option);
        }

        /// <summary>
        /// Makes the file of a kind of new disk whose maker is <see cref="StorageImageSize.DskContainerMaker"/>.
        /// </summary>
        /// <param name="kind">
        /// The kind. Its maker option is four numbers with commas between them: cylinders, sides, sectors a track
        /// has room for, and the size code of a sector.
        /// </param>
        /// <param name="file">
        /// The bytes of the file, in the form "MV - CPC"; empty when the result is <c>false</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was made; <c>false</c> when the option is not four numbers or a number is
        /// outside the range <see cref="NewUnformatted"/> takes.
        /// </returns>
        public static bool TryNewUnformatted(in StorageImageSize kind, out byte[] file)
        {
            file = Array.Empty<byte>();
            string[] parts = (kind.MakerOption ?? string.Empty).Split(',');
            if (parts.Length != 4) return false;
            int[] numbers = new int[4];
            for (int i = 0; i < 4; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return false;
            }
            try
            {
                file = NewUnformatted(numbers[0], numbers[1], numbers[2], numbers[3], extended: false);
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Opens an image.
        /// </summary>
        /// <param name="file">
        /// The whole file. The image keeps this array and changes it when the disk is written.
        /// </param>
        /// <param name="writeProtected">
        /// Whether the disk is write-protected.
        /// </param>
        /// <param name="write">
        /// Takes each changed piece, or <c>null</c> when the changes stay in <paramref name="file"/> only.
        /// </param>
        /// <returns>
        /// The disk, or <c>null</c> when the file is not a <c>.dsk</c> image of one of the two forms.
        /// </returns>
        public static CpcDiskImage? TryOpen(byte[] file, bool writeProtected, ImageWriter? write)
        {
            if (file == null || !IsDiskImage(file)) return null;
            if (file[TrackCountAt] == 0) return null;
            return new CpcDiskImage(file, StartsWith(file, "EXTENDED CPC DSK"), writeProtected, write);
        }

        /// <inheritdoc/>
        public int SectorCount(int cylinder, int side)
        {
            int block = BlockOf(cylinder, side);
            return block < 0 ? 0 : _tracks[block].Count;
        }

        /// <inheritdoc/>
        public int Gap3Length(int cylinder, int side)
        {
            int block = BlockOf(cylinder, side);
            return block < 0 ? 0 : _tracks[block].Gap3;
        }

        /// <inheritdoc/>
        public FloppySectorId SectorId(int cylinder, int side, int index)
        {
            int block = BlockOf(cylinder, side);
            if (block < 0 || index < 0 || index >= _tracks[block].Count) return default;
            return _tracks[block].Ids[index];
        }

        /// <inheritdoc/>
        public int ReadSector(int cylinder, int side, int index, byte[] buffer)
        {
            int block = BlockOf(cylinder, side);
            if (block < 0 || index < 0 || index >= _tracks[block].Count) return 0;
            Track track = _tracks[block];
            int count = Math.Min(OneCopy(track.Ids[index]), buffer.Length);
            Array.Copy(_file, track.DataStart[index], buffer, 0, count);
            return count;
        }

        /// <inheritdoc/>
        public bool WriteSector(int cylinder, int side, int index, byte[] data, int count, bool deleted)
        {
            int block = BlockOf(cylinder, side);
            if (IsWriteProtected || block < 0 || index < 0 || index >= _tracks[block].Count) return false;
            Track track = _tracks[block];
            FloppySectorId old = track.Ids[index];
            if (count > OneCopy(old)) count = OneCopy(old);
            Array.Copy(data, 0, _file, track.DataStart[index], count);
            Changed(track.DataStart[index], count);

            byte status1 = (byte)(old.Status1 & ~Status1ErrorBits);
            byte status2 = (byte)((old.Status2 & ~Status2MarkBits) | (deleted ? DeletedDataMark : 0));
            if (status1 != old.Status1 || status2 != old.Status2)
            {
                int entry = _blockStart[block] + SectorListAt + (index * SectorEntrySize);
                _file[entry + 4] = status1;
                _file[entry + 5] = status2;
                Changed(entry + 4, 2);
                track.Ids[index] = new FloppySectorId(old.Cylinder, old.Head, old.Sector, old.SizeCode, status1, status2, old.DataLength);
            }
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The track must fit in the room the file has for it. In the form "MV - CPC" every sector of the track gets
        /// the room of the biggest one ("If the track contains different sized sectors, then the data allocated must be
        /// the size of the biggest sector").
        /// </remarks>
        public bool FormatTrack(int cylinder, int side, FloppySectorId[] sectors, int count, byte gap3, byte fill)
        {
            int block = BlockOf(cylinder, side);
            if (IsWriteProtected || block < 0 || _blockStart[block] < 0 || count < 0 || count > MaxSectors) return false;

            int biggest = 0;
            int needed = BlockHeaderSize;
            for (int i = 0; i < count; i++)
            {
                if ((sectors[i].SizeCode & 7) > biggest) biggest = sectors[i].SizeCode & 7;
                needed += sectors[i].Size;
            }
            if (!_extended) needed = BlockHeaderSize + (count * StoredFor(biggest));
            if (needed > _blockRoom[block]) return false;

            int start = _blockStart[block];
            Array.Clear(_file, start, _blockRoom[block]);
            s_trackTag.CopyTo(_file, start);
            _file[start + TrackNumberAt] = (byte)cylinder;
            _file[start + SideNumberAt] = (byte)side;
            _file[start + SectorSizeAt] = (byte)(_extended && count > 0 ? sectors[0].SizeCode : biggest);
            _file[start + SectorCountAt] = (byte)count;
            _file[start + Gap3At] = gap3;
            _file[start + FillerAt] = fill;
            int data = start + BlockHeaderSize;
            for (int i = 0; i < count; i++)
            {
                int entry = start + SectorListAt + (i * SectorEntrySize);
                int room = _extended ? sectors[i].Size : StoredFor(biggest);
                _file[entry] = sectors[i].Cylinder;
                _file[entry + 1] = sectors[i].Head;
                _file[entry + 2] = sectors[i].Sector;
                _file[entry + 3] = sectors[i].SizeCode;
                if (_extended)
                {
                    _file[entry + 6] = (byte)room;
                    _file[entry + 7] = (byte)(room >> 8);
                }
                Array.Fill(_file, fill, data, room);
                data += room;
            }

            _tracks[block] = ReadTrack(start, _blockRoom[block]);
            Changed(start, _blockRoom[block]);
            return true;
        }

        // ── Private methods ──────────────────────────────────────────────────────

        private static bool StartsWith(ReadOnlySpan<byte> data, string text)
        {
            if (data.Length < text.Length) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (data[i] != text[i]) return false;
            }
            return true;
        }

        private static void PutText(byte[] file, int at, string text)
        {
            for (int i = 0; i < text.Length; i++) file[at + i] = (byte)text[i];
        }

        // The number of bytes a track of the form "MV - CPC" keeps for each sector of size code n.
        private static int StoredFor(int n) => n == 6 ? StoredOfAnEightKSector : 128 << (n & 7);

        // The bytes of one copy of the sector's data: what the file holds, and no more than the sector's size.
        private static int OneCopy(FloppySectorId id) => Math.Min(id.DataLength, id.Size);

        // The number of the track block for a cylinder and a side, or -1 when the image has no such track.
        private int BlockOf(int cylinder, int side)
        {
            if (cylinder < 0 || cylinder >= _cylinders || side < 0 || side >= _sides) return -1;
            return (cylinder * _sides) + side;
        }

        // Reads the sector information list of the track block at `start`. A block without the tag "Track-Info" is a
        // track without sectors.
        private Track ReadTrack(int start, int room)
        {
            Track track = new Track();
            for (int i = 0; i < s_trackTag.Length - 2; i++)
            {
                if (_file[start + i] != s_trackTag[i]) return track;
            }

            int count = _file[start + SectorCountAt];
            if (count > MaxSectors) count = MaxSectors;
            int each = StoredFor(_file[start + SectorSizeAt]);
            int data = start + BlockHeaderSize;
            int end = start + room;
            track.Gap3 = _file[start + Gap3At];
            track.Ids = new FloppySectorId[count];
            track.DataStart = new int[count];
            for (int i = 0; i < count; i++)
            {
                int entry = start + SectorListAt + (i * SectorEntrySize);
                int stored = _extended ? _file[entry + 6] | (_file[entry + 7] << 8) : each;

                // Data that would lie past the end of the block is not there.
                int have = Math.Min(stored, Math.Max(0, end - data));
                track.Ids[i] = new FloppySectorId(_file[entry], _file[entry + 1], _file[entry + 2], _file[entry + 3], _file[entry + 4], _file[entry + 5], have);
                track.DataStart[i] = data;
                data += stored;
                track.Count = i + 1;
            }
            return track;
        }

        // Hands a changed piece of the file to the writer.
        private void Changed(int start, int count)
        {
            if (_write == null || count <= 0) return;
            byte[] piece = new byte[count];
            Array.Copy(_file, start, piece, 0, count);
            _write(start, piece);
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        // The sectors of one track, in the order of the file, which is the order they pass the head.
        private sealed class Track
        {
            public int Count;
            public int Gap3;
            public FloppySectorId[] Ids = Array.Empty<FloppySectorId>();
            public int[] DataStart = Array.Empty<int>();
        }
    }
}
