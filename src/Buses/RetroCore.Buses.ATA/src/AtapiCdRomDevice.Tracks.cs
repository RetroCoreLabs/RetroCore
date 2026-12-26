//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    // The tracks of the disc and the sectors in them: which track a block is in, what kind
    // of sector it is, and which bytes of it READ (10) and READ CD send (SFF-8020i rev 2.6
    // section 8, Figure 11, sections 10.8.12 and 10.8.15).
    public sealed partial class AtapiCdRomDevice
    {
        // Where the fields of a 2352-byte sector start (SFF-8020i rev 2.6 Figure 11): the
        // 12-byte sync field at 0, the 4-byte header at 12, the 8-byte Mode 2 sub-header at 16;
        // user data at 16 in a Mode 1 sector and at 24 in a Mode 2 Form 1 / Form 2 sector.
        private const int HeaderOffset = 12;
        private const int SubHeaderOffset = 16;
        private const int Mode1UserDataOffset = 16;
        private const int Form1UserDataOffset = 24;

        // The columns of Table 99.
        private const int ColumnCdda = 0;
        private const int ColumnMode1 = 1;
        private const int ColumnMode2 = 2;
        private const int ColumnForm1 = 3;
        private const int ColumnForm2 = 4;
        private const int Columns = 5;

        // SFF-8020i rev 2.6 Table 99, "Number of Bytes Returned Based on Data Selection Field".
        // One row per value of byte 9 bits 7-3 (row = flags >> 3), one cell per sector type:
        // CD-DA, Mode 1, Mode 2 non XA, Mode 2 Form 1, Mode 2 Form 2. A cell holds the flag
        // byte whose fields are sent (the table's "(10h)"-style cells name another row) in bits
        // 23-16 and the byte count in bits 15-0; 0 is "Illegal". Rows the table does not list
        // (08h, 80h, 88h) are illegal: "Requests for transfers not specified by this table
        // shall not be supported and treated as Illegal".
        //
        // Four printed counts cannot be the fields their row names, and the field sums are used
        // instead: Mode 1 38h (header 4 + user 2048 + EDC/ECC 288 = 2340, printed 2344), Mode 1
        // B8h (sync 12 + header 4 + user 2048 + EDC/ECC 288 = 2352, printed 2344), Mode 2 Form 1
        // 18h (user 2048 + EDC/ECC 280 = 2328, printed 2336) and Mode 2 Form 1 58h (sub-header 8
        // + user 2048 + EDC/ECC 280 = 2336, printed 2344). Three of the printed counts would run
        // past the end of the 2352-byte sector; the fourth would cut its last 8 ECC bytes.
        //
        // The table counts an 8-byte "sub-header" for Mode 1 and Mode 2 non-XA sectors too
        // (40h = 8, 60h = 12, E0h = 24), though Figure 11 gives those sectors none; bytes 16-23
        // of the sector, where a sub-header would be, are sent, as the counts say.
        private static readonly int[] ReadCdTable =
        {
            // 00h: no data (handled before the table is used)
            0, 0, 0, 0, 0,
            // 08h
            0, 0, 0, 0, 0,
            // 10h user data
            Cell(0x10, 2352), Cell(0x10, 2048), Cell(0x10, 2336), Cell(0x10, 2048), Cell(0x10, 2328),
            // 18h user data + EDC/ECC
            Cell(0x10, 2352), Cell(0x18, 2336), Cell(0x10, 2336), Cell(0x18, 2328), Cell(0x10, 2328),
            // 20h header only
            Cell(0x10, 2352), Cell(0x20, 4), Cell(0x20, 4), Cell(0x20, 4), Cell(0x20, 4),
            // 28h header only + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // 30h header & user data
            Cell(0x10, 2352), Cell(0x30, 2052), Cell(0x30, 2340), 0, 0,
            // 38h header & user data + EDC/ECC
            Cell(0x10, 2352), Cell(0x38, 2340), Cell(0x30, 2340), 0, 0,
            // 40h sub-header only
            Cell(0x10, 2352), Cell(0x40, 8), Cell(0x40, 8), Cell(0x40, 8), Cell(0x40, 8),
            // 48h sub-header only + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // 50h sub-header & user data
            Cell(0x10, 2352), Cell(0x10, 2048), Cell(0x10, 2336), Cell(0x50, 2056), Cell(0x50, 2336),
            // 58h sub-header & user data + EDC/ECC
            Cell(0x10, 2352), Cell(0x10, 2048), Cell(0x10, 2336), Cell(0x58, 2336), Cell(0x50, 2336),
            // 60h all headers only
            Cell(0x10, 2352), Cell(0x60, 12), Cell(0x60, 12), Cell(0x60, 12), Cell(0x60, 12),
            // 68h all headers only + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // 70h all headers & user data
            Cell(0x10, 2352), Cell(0x30, 2052), Cell(0x30, 2340), Cell(0x70, 2060), Cell(0x70, 2340),
            // 78h all headers & user data + EDC/ECC
            Cell(0x10, 2352), Cell(0x30, 2052), Cell(0x30, 2340), Cell(0x78, 2340), Cell(0x78, 2340),
            // 80h
            0, 0, 0, 0, 0,
            // 88h
            0, 0, 0, 0, 0,
            // 90h sync & user data
            Cell(0x10, 2352), 0, 0, 0, 0,
            // 98h sync & user data + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // A0h sync & header only
            Cell(0x10, 2352), Cell(0xA0, 16), Cell(0xA0, 16), Cell(0xA0, 16), Cell(0xA0, 16),
            // A8h sync & header only + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // B0h sync & header & user data
            Cell(0x10, 2352), Cell(0xB0, 2064), Cell(0xB0, 2352), 0, 0,
            // B8h sync & header & user data + EDC/ECC
            Cell(0x10, 2352), Cell(0xB8, 2352), Cell(0xB0, 2352), 0, 0,
            // C0h sync & sub-header only
            Cell(0x10, 2352), 0, 0, 0, 0,
            // C8h sync & sub-header only + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // D0h sync & sub-header & user data
            Cell(0x10, 2352), Cell(0x10, 2048), Cell(0x10, 2336), 0, 0,
            // D8h sync & sub-header & user data + EDC/ECC
            Cell(0x10, 2352), Cell(0x10, 2048), Cell(0x10, 2336), 0, 0,
            // E0h sync & all headers only
            Cell(0x10, 2352), Cell(0xE0, 24), Cell(0xE0, 24), Cell(0xE0, 24), Cell(0xE0, 24),
            // E8h sync & all headers only + EDC/ECC
            Cell(0x10, 2352), 0, 0, 0, 0,
            // F0h sync & all headers & user data
            Cell(0x10, 2352), Cell(0xF0, 2064), Cell(0xF0, 2352), Cell(0xF0, 2072), Cell(0xF0, 2352),
            // F8h sync & all headers & user data + EDC/ECC
            Cell(0x10, 2352), Cell(0xF8, 2352), Cell(0xF0, 2352), Cell(0xF8, 2352), Cell(0xF0, 2352),
        };

        // Read the disc's track list and check that it is one: tracks numbered up by one, the
        // first starting at block 0, each starting where the one before ends, and the last
        // ending at the lead-out.
        private static CdTrack[] ReadTrackList(ICdRomMedium medium)
        {
            int count = medium.TrackCount;
            if (count < 1 || count > 99)
            {
                throw new ArgumentException("A disc holds 1 to 99 tracks; this one says " + count + ".", nameof(medium));
            }
            CdTrack[] tracks = new CdTrack[count];
            for (int i = 0; i < count; i++)
            {
                CdTrack t = medium.GetTrack(i);
                if (i == 0 && t.PregapLba != 0)
                {
                    throw new ArgumentException("The first track of a disc must take block 0.", nameof(medium));
                }
                if (i > 0 && (t.Number != tracks[i - 1].Number + 1 || t.PregapLba != tracks[i - 1].EndLba))
                {
                    throw new ArgumentException(
                        "Track " + t.Number + " does not follow track " + tracks[i - 1].Number + " on the disc.", nameof(medium));
                }
                tracks[i] = t;
            }
            if (tracks[count - 1].EndLba != medium.BlockCount)
            {
                throw new ArgumentException("The last track of the disc does not end at the lead-out.", nameof(medium));
            }
            return tracks;
        }

        // The place in the track list of the track that holds `lba` (the last track for an
        // address at or past the lead-out).
        private int FindTrack(uint lba)
        {
            CdTrack hint = _tracks[_trackHint];
            if (lba >= hint.PregapLba && lba < hint.EndLba)
            {
                return _trackHint;
            }
            int last = _tracks.Length - 1;
            for (int i = 0; i < last; i++)
            {
                if (lba < _tracks[i].EndLba)
                {
                    _trackHint = i;
                    return i;
                }
            }
            _trackHint = last;
            return last;
        }

        // The place in the track list of the track numbered `number`, or -1.
        private int TrackIndexOfNumber(int number)
        {
            for (int i = 0; i < _tracks.Length; i++)
            {
                if (_tracks[i].Number == number)
                {
                    return i;
                }
            }
            return -1;
        }

        // The ADR / Control byte of a TOC or sub-channel entry for a track: ADR 1 (current
        // position, Table 117) in bits 7-4, the track's control nibble (Table 132) in bits 3-0.
        private static byte AdrControl(CdTrack track) => (byte)(0x10 | track.Control);

        // The disc type byte of the full TOC's A0h entry (Table 131).
        private byte DiscTypeByte() => _tracks[0].Format == CdTrackFormat.Mode2Raw ? (byte)0x20 : (byte)0x00;

        private static int FromBcd(byte value) => ((value >> 4) * 10) + (value & 0x0F);

        // What kind of sector block `lba` is. A block in the pre-gap (index 0) of a data track
        // is a pre-gap block whatever it holds (section 8: a read stops at "a pre-gap area ...
        // (i.e. a block with index equal to 0)"). For a track held as raw sectors the header's
        // data mode byte (byte 15) decides, and for Mode 2 the Form bit of the sub-header's
        // submode byte (byte 18 bit 5); the sector is left in _raw. A Mode 2 sector is taken as
        // CD-ROM XA (Form 1 or Form 2): the sector itself cannot tell a non-XA Mode 2 sector
        // from an XA one, and an XA disc is what a Mode 2 track holds in practice. Not from the
        // standard: that reading is chosen for this model.
        private SectorKind ClassifySector(uint lba, out CdTrack track)
        {
            track = _tracks[FindTrack(lba)];
            if (track.IsAudio)
            {
                return SectorKind.Audio;
            }
            if (lba < track.StartLba)
            {
                return SectorKind.Pregap;
            }
            if (!track.HasRawSectors)
            {
                return SectorKind.Mode1;
            }
            _medium!.ReadRawSector(lba, _raw);
            switch (_raw[15])
            {
                case 1:
                    return SectorKind.Mode1;
                case 2:
                    return (_raw[18] & 0x20) != 0 ? SectorKind.Form2 : SectorKind.Form1;
                default:
                    // Mode 0 (a gap: no user data), or a reserved mode byte.
                    return SectorKind.Mode0;
            }
        }

        // How many blocks from `lba` READ (10) / (12) can send before it must stop, and why it
        // stops (section 10.8.12 and section 8, CD-ROM error reporting):
        //  - an audio block, or a Mode 2 Form 2 block: ILLEGAL MODE FOR THIS TRACK, with ILI;
        //  - a pre-gap block or a Mode 0 block: END OF USER AREA ENCOUNTERED ON THIS TRACK;
        //  - a change of data mode (Mode 1 to Mode 2 Form 1 or back): the same.
        private uint ScanUserDataRead(uint lba, uint blocks, out byte stopAsc, out bool stopIli)
        {
            SectorKind first = SectorKind.Mode1;
            for (uint i = 0; i < blocks; i++)
            {
                SectorKind kind = ClassifySector(lba + i, out CdTrack _);
                if (kind == SectorKind.Audio || kind == SectorKind.Form2)
                {
                    stopAsc = AscIllegalModeForThisTrack;
                    stopIli = true;
                    return i;
                }
                if (kind == SectorKind.Pregap || kind == SectorKind.Mode0 || (i > 0 && kind != first))
                {
                    stopAsc = AscEndOfUserArea;
                    stopIli = false;
                    return i;
                }
                first = kind;
            }
            stopAsc = 0;
            stopIli = false;
            return blocks;
        }

        // Check every block of a READ CD and add up the bytes it sends. Returns the byte count
        // of the blocks that can be sent; `good` is how many they are, and `stopAsc` why the
        // next one cannot be:
        //  - a pre-gap block of a data track or a Mode 0 block: END OF USER AREA (section 8;
        //    Table 99 has no column for Mode 0 either);
        //  - a block that is not the Expected Sector Type (Table 94): ILLEGAL MODE FOR THIS
        //    TRACK, which "Mode 2" (011b, the non-XA 2336-byte sector) always is here, see
        //    ClassifySector;
        //  - with the type "Any", a change between CD-ROM and CD-DA blocks, at which the drive
        //    "shall always terminate a command" (Table 94): END OF USER AREA, the sense section
        //    8 gives for a change of information type;
        //  - fields Table 99 calls illegal for the block, or fields a track of user data only
        //    does not hold: INVALID FIELD IN COMMAND PACKET.
        private long ScanReadCd(uint lba, uint blocks, int flags, int expected, int extra, out uint good, out byte stopAsc)
        {
            long total = 0;
            bool firstIsAudio = false;
            for (uint i = 0; i < blocks; i++)
            {
                SectorKind kind = ClassifySector(lba + i, out CdTrack track);
                byte asc = 0;
                if (kind == SectorKind.Pregap || kind == SectorKind.Mode0)
                {
                    asc = AscEndOfUserArea;
                }
                else if (!MatchesExpectedType(kind, expected))
                {
                    asc = AscIllegalModeForThisTrack;
                }
                else if (expected == 0 && i > 0 && (kind == SectorKind.Audio) != firstIsAudio)
                {
                    asc = AscEndOfUserArea;
                }
                else
                {
                    int cell = ReadCdTable[((flags >> 3) * Columns) + Column(kind)];
                    if (cell == 0 || (!track.HasRawSectors && (cell >> 16) != 0x10))
                    {
                        asc = AscInvalidFieldInCommandPacket;
                    }
                    else
                    {
                        total += (cell & 0xFFFF) + extra;
                    }
                }
                if (asc != 0)
                {
                    good = i;
                    stopAsc = asc;
                    return total;
                }
                if (i == 0)
                {
                    firstIsAudio = kind == SectorKind.Audio;
                }
            }
            good = blocks;
            stopAsc = 0;
            return total;
        }

        // Expected Sector Type (Table 94): 000b any, 001b CD-DA, 010b Mode 1, 011b Mode 2
        // (non-XA), 100b Mode 2 Form 1, 101b Mode 2 Form 2.
        private static bool MatchesExpectedType(SectorKind kind, int expected)
        {
            switch (expected)
            {
                case 0:
                    return true;
                case 1:
                    return kind == SectorKind.Audio;
                case 2:
                    return kind == SectorKind.Mode1;
                case 4:
                    return kind == SectorKind.Form1;
                case 5:
                    return kind == SectorKind.Form2;
                default:
                    return false;
            }
        }

        private static int Column(SectorKind kind)
        {
            switch (kind)
            {
                case SectorKind.Audio:
                    return ColumnCdda;
                case SectorKind.Mode1:
                    return ColumnMode1;
                case SectorKind.Form1:
                    return ColumnForm1;
                case SectorKind.Form2:
                    return ColumnForm2;
                default:
                    return ColumnMode2;
            }
        }

        // The 2048 bytes of user data READ (10) / (12) send for a block that ScanUserDataRead
        // passed: from the image of a user-data track, or bytes 16-2063 of a Mode 1 sector or
        // 24-2071 of a Mode 2 Form 1 sector.
        private int ReadUserData(uint lba, byte[] destination)
        {
            CdTrack track = _tracks[FindTrack(lba)];
            if (!track.HasRawSectors)
            {
                _medium!.ReadBlock(lba, destination.AsSpan(0, UserDataSize));
                return UserDataSize;
            }
            _medium!.ReadRawSector(lba, _raw);
            int offset = _raw[15] == 2 ? Form1UserDataOffset : Mode1UserDataOffset;
            _raw.AsSpan(offset, UserDataSize).CopyTo(destination);
            return UserDataSize;
        }

        // The fields READ CD sends for a block that ScanReadCd passed: one unbroken run of the
        // sector, from the first field asked for (Table 99, the row the cell names), as long as
        // the cell's count.
        private int ReadCdFields(uint lba, int flags, byte[] destination)
        {
            SectorKind kind = ClassifySector(lba, out CdTrack track);
            int cell = ReadCdTable[((flags >> 3) * Columns) + Column(kind)];
            int fields = cell >> 16;
            int count = cell & 0xFFFF;
            if (!track.HasRawSectors)
            {
                _medium!.ReadBlock(lba, destination.AsSpan(0, UserDataSize));
                return UserDataSize;
            }
            if (kind == SectorKind.Audio)
            {
                // An audio track: every row sends the 2352 bytes of audio (Table 99, "(10h)"
                // in every CD-DA cell; layout Table 101).
                _medium!.ReadRawSector(lba, destination.AsSpan(0, RawSectorSize));
                return RawSectorSize;
            }
            int start;
            if ((fields & 0x80) != 0)
            {
                start = 0;
            }
            else if (((fields >> 5) & 0x03) == 1 || ((fields >> 5) & 0x03) == 3)
            {
                start = HeaderOffset;
            }
            else if (((fields >> 5) & 0x03) == 2)
            {
                start = SubHeaderOffset;
            }
            else
            {
                start = kind == SectorKind.Form1 || kind == SectorKind.Form2 ? Form1UserDataOffset : Mode1UserDataOffset;
            }
            if (start + count > RawSectorSize)
            {
                throw new InvalidOperationException("READ CD table cell runs past the end of the sector.");
            }
            _raw.AsSpan(start, count).CopyTo(destination);
            return count;
        }

        private static int Cell(int fields, int count) => (fields << 16) | count;

        // The kinds of sector the drive tells apart.
        private enum SectorKind
        {
            Audio,
            Pregap,
            Mode0,
            Mode1,
            Form1,
            Form2,
        }
    }
}
