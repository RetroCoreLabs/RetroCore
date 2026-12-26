//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;

namespace RetroCore.Chips.Atari.Storage.Stx
{
    /// <summary>
    /// A parsed PASTI (<c>.stx</c>) Atari ST floppy image — the copy-protection-preserving
    /// dump format produced by the Pasti imaging tool / Discovery Cartridge.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a pure, FDC-independent parser + data model: it turns the raw <c>.stx</c>
    /// bytes into a tree of <see cref="StxTrack"/> / <see cref="StxSector"/> objects with
    /// the per-sector address fields, data, fuzzy (weak-bit) masks, track images and the
    /// presence of variable-bit-width timing. Nothing here drives a floppy controller —
    /// wiring this model into a WD1772 read path (so protected disks actually boot) is a
    /// separate, deliberately decoupled step (see the STX integration plan).
    /// </para>
    /// <para><b>File layout</b> (all multi-byte header/record fields little-endian unless
    /// noted):</para>
    /// Header (16 bytes):
    ///  - <c>0x00</c>..<c>0x03</c> — file id, always <c>"RSY\0"</c>.
    ///  - <c>0x04</c>..<c>0x05</c> — version (only 3 is known).
    ///  - <c>0x06</c>..<c>0x07</c> — imaging tool (<c>0x01</c> Atari tool / <c>0xCC</c> Discovery Cartridge).
    ///  - <c>0x0A</c> — track-block count.
    ///  - <c>0x0B</c> — revision (<c>0x00</c> old pasti, <c>0x02</c> new pasti timing tables).
    /// Each track block is <c>BlockSize</c> bytes and starts with a 16-byte track header,
    /// optionally followed by sector descriptors, fuzzy-mask bytes, a track image and the
    /// sectors' data — see <see cref="StxTrack"/>.
    /// </remarks>
    public sealed class StxDiskImage
    {
        /// <summary>The 4-byte file id that opens every PASTI image (<c>"RSY\0"</c>).</summary>
        public static readonly byte[] MagicRsy = { (byte)'R', (byte)'S', (byte)'Y', 0x00 };

        private const int HeaderSize = 16;
        private const int TrackHeaderSize = 16;
        private const int SectorBlockSize = 16;

        // Track flag bits (track header Flags field).
        private const int TrackFlagSectorBlock = 1 << 0;   // track carries sector descriptor blocks
        private const int TrackFlagTrackImage = 1 << 6;    // track carries a raw track image
        private const int TrackFlagTrackImageSync = 1 << 7; // track image is prefixed with a sync position

        private readonly StxTrack[] _tracks;

        private StxDiskImage(ushort version, ushort imagingTool, byte revision, StxTrack[] tracks)
        {
            Version = version;
            ImagingTool = imagingTool;
            Revision = revision;
            _tracks = tracks;
        }

        /// <summary>PASTI format version (3 for every known image).</summary>
        public ushort Version { get; }

        /// <summary>Imaging tool id: <c>0x01</c> = Atari tool, <c>0xCC</c> = Discovery Cartridge.</summary>
        public ushort ImagingTool { get; }

        /// <summary>Revision byte: <c>0x00</c> = old pasti, <c>0x02</c> = new pasti (per-sector timing tables).</summary>
        public byte Revision { get; }

        /// <summary>Number of track blocks parsed from the image.</summary>
        public int TrackCount => _tracks.Length;

        /// <summary>
        /// The parsed track blocks, in file order. Index is the block index, NOT the
        /// physical (track, side) — read each track's <see cref="StxTrack.TrackNumber"/> /
        /// <see cref="StxTrack.Side"/> to map it to a physical location.
        /// </summary>
        /// <param name="index">Zero-based track-block index (0..<see cref="TrackCount"/>-1).</param>
        /// <returns>The track at <paramref name="index"/>.</returns>
        public StxTrack this[int index] => _tracks[index];

        /// <summary>
        /// Find the track block for a given physical track number and side, or
        /// <see langword="null"/> when the image has no such track.
        /// </summary>
        /// <param name="track">Physical track number (0-based).</param>
        /// <param name="side">Head side (0 or 1).</param>
        /// <returns>The matching <see cref="StxTrack"/>, or <see langword="null"/>.</returns>
        public StxTrack? FindTrack(int track, int side)
        {
            for (int i = 0; i < _tracks.Length; i++)
            {
                StxTrack t = _tracks[i];
                if (t.TrackNumber == track && t.Side == side) return t;
            }
            return null;
        }

        /// <summary>
        /// Heuristic: does this buffer look like a PASTI <c>.stx</c> image? Checks only the
        /// 4-byte <c>"RSY\0"</c> magic, so it is cheap enough for format auto-detection.
        /// </summary>
        /// <param name="data">Candidate image bytes.</param>
        /// <returns><see langword="true"/> when the buffer starts with the PASTI magic.</returns>
        public static bool LooksLikeStx(ReadOnlySpan<byte> data)
        {
            if (data.Length < HeaderSize) return false;
            return data[0] == MagicRsy[0] && data[1] == MagicRsy[1]
                && data[2] == MagicRsy[2] && data[3] == MagicRsy[3];
        }

        /// <summary>
        /// Parse a PASTI <c>.stx</c> image from a byte buffer.
        /// </summary>
        /// <param name="data">The complete <c>.stx</c> file bytes.</param>
        /// <returns>The parsed <see cref="StxDiskImage"/>.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="data"/> is too short or does not start with the
        /// <c>"RSY\0"</c> magic.
        /// </exception>
        /// <exception cref="System.IO.InvalidDataException">
        /// Thrown when a track or sector block runs past the end of the buffer (a truncated
        /// or corrupt image).
        /// </exception>
        public static StxDiskImage Parse(byte[] data)
        {
            if (data is null) throw new ArgumentNullException(nameof(data));
            if (data.Length < HeaderSize)
                throw new ArgumentException("STX image is shorter than the 16-byte header.", nameof(data));
            if (!LooksLikeStx(data))
                throw new ArgumentException("Not an STX image (missing 'RSY\\0' magic).", nameof(data));

            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
            ushort imagingTool = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6));
            byte trackCount = data[10];
            byte revision = data[11];

            StxTrack[] tracks = new StxTrack[trackCount];

            int pos = HeaderSize;
            for (int t = 0; t < trackCount; t++)
            {
                if (pos + TrackHeaderSize > data.Length)
                    throw new System.IO.InvalidDataException(
                        $"STX track {t} header runs past end of file (pos={pos}, len={data.Length}).");

                int blockStart = pos;
                uint blockSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
                uint fuzzySize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 4));
                ushort sectorsCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 8));
                ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 10));
                ushort mfmSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 12));
                byte trackNumberRaw = data[pos + 14];
                byte recordType = data[pos + 15];

                if (blockStart + (long)blockSize > data.Length)
                    throw new System.IO.InvalidDataException(
                        $"STX track {t} block runs past end of file (start={blockStart}, blockSize={blockSize}, len={data.Length}).");

                tracks[t] = ParseTrack(
                    data, blockStart, blockSize, fuzzySize, sectorsCount, flags, mfmSize,
                    trackNumberRaw, recordType, revision);

                // Advance to the next track block by its declared size (the canonical way —
                // the block may contain trailing timing data we don't index byte-for-byte).
                pos = blockStart + (int)blockSize;
            }

            return new StxDiskImage(version, imagingTool, revision, tracks);
        }

        /// <summary>
        /// Parse a single track block into an <see cref="StxTrack"/> (sectors, fuzzy masks,
        /// track image), honouring the track-flag layout variants.
        /// </summary>
        private static StxTrack ParseTrack(
            byte[] data, int blockStart, uint blockSize, uint fuzzySize, ushort sectorsCount,
            ushort flags, ushort mfmSize, byte trackNumberRaw, byte recordType, byte revision)
        {
            int trackNumber = trackNumberRaw & 0x7F;
            int side = (trackNumberRaw >> 7) & 0x01;
            bool hasTrackImage = (flags & TrackFlagTrackImage) != 0;

            // Empty / track-image-only block (no sector descriptors).
            if (sectorsCount == 0)
            {
                byte[]? imgOnly = hasTrackImage
                    ? ReadTrackImage(data, blockStart + TrackHeaderSize, flags, out _)
                    : null;
                return new StxTrack(trackNumber, side, mfmSize, recordType,
                    Array.Empty<StxSector>(), imgOnly);
            }

            int afterHeader = blockStart + TrackHeaderSize;

            // "Simple" track: SectorsCount × 512-byte sectors, no descriptor blocks. The
            // address fields are synthesised (track/side from the header, sector = n+1,
            // size = 512), matching how a standard formatted track reads.
            if ((flags & TrackFlagSectorBlock) == 0)
            {
                StxSector[] simple = new StxSector[sectorsCount];
                for (int s = 0; s < sectorsCount; s++)
                {
                    int dataPos = afterHeader + s * 512;
                    byte[] secData = ReadSlice(data, dataPos, 512, "simple sector data");
                    simple[s] = StxSector.CreateSimple(
                        idTrack: (byte)trackNumber, idHead: (byte)side, idSector: (byte)(s + 1),
                        idSize: 2 /* 128<<2 = 512 */, data: secData);
                }
                return new StxTrack(trackNumber, side, mfmSize, recordType, simple, null);
            }

            // Full track: SectorsCount descriptor blocks, then fuzzy bytes, then the
            // optional track image, then the sectors' data (referenced by DataOffset).
            int descPos = afterHeader;
            int fuzzyBase = descPos + sectorsCount * SectorBlockSize;
            int trackDataBase = fuzzyBase + (int)fuzzySize;

            byte[]? trackImage = null;
            int trackImageSize = 0;
            if (hasTrackImage)
            {
                trackImage = ReadTrackImage(data, trackDataBase, flags, out trackImageSize);
            }

            // First parse every descriptor, then resolve data / fuzzy slices, walking the
            // fuzzy region sector-by-sector exactly as the format lays it out.
            StxSector[] sectors = new StxSector[sectorsCount];
            int fuzzyPos = fuzzyBase;
            int maxOffsetSectorEnd = 0;   // end of the last sector's data within the track-data region
            bool anyVariableTime = false;
            for (int s = 0; s < sectorsCount; s++)
            {
                int sp = descPos + s * SectorBlockSize;
                uint dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(sp));
                ushort bitPosition = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(sp + 4));
                ushort readTime = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(sp + 6));
                byte idTrack = data[sp + 8];
                byte idHead = data[sp + 9];
                byte idSector = data[sp + 10];
                byte idSize = data[sp + 11];
                // ID_CRC is stored BIG-endian in the descriptor (it mirrors the on-disk
                // address-field CRC, which the FDC computes MSB-first).
                ushort idCrc = (ushort)((data[sp + 12] << 8) | data[sp + 13]);
                byte fdcStatus = data[sp + 14];
                byte reserved = data[sp + 15];

                bool isRnf = (fdcStatus & StxSector.FlagRnf) != 0;
                byte[]? secData = null;
                byte[]? fuzzyData = null;

                if (!isRnf)
                {
                    int sectorSize = 128 << (idSize & 0x03);
                    secData = ReadSlice(data, trackDataBase + (int)dataOffset, sectorSize, "sector data");

                    if ((fdcStatus & StxSector.FlagFuzzy) != 0)
                    {
                        fuzzyData = ReadSlice(data, fuzzyPos, sectorSize, "fuzzy mask");
                        fuzzyPos += sectorSize;
                    }

                    int end = (int)dataOffset + sectorSize;
                    if (end > maxOffsetSectorEnd) maxOffsetSectorEnd = end;
                    if ((fdcStatus & StxSector.FlagVariableTime) != 0) anyVariableTime = true;
                }

                sectors[s] = new StxSector(
                    dataOffset, bitPosition, readTime, idTrack, idHead, idSector, idSize,
                    idCrc, fdcStatus, reserved, secData, fuzzyData);
            }

            // Optional variable-bit-width timing tables follow the sector data (revision 2):
            // a 4-byte header (flags + size) then one big-endian 16-bit value per 16 FDC
            // bytes, sliced (SectorSize/16)*2 bytes per variable-time sector. Revision-0
            // images use a fixed default table (applied later, not stored per sector).
            if (anyVariableTime && revision == 2)
                ParseTimingTables(data, trackDataBase, maxOffsetSectorEnd, sectors);

            return new StxTrack(trackNumber, side, mfmSize, recordType, sectors, trackImage);
        }

        /// <summary>
        /// Parse the revision-2 per-track timing region and attach each variable-time
        /// sector's slice. The region starts after the last sector's data; its 4-byte header
        /// is the timing flags (u16 LE) + size (u16 LE), then the table bytes.
        /// </summary>
        private static void ParseTimingTables(byte[] data, int trackDataBase, int maxOffsetSectorEnd, StxSector[] sectors)
        {
            int timingPos = trackDataBase + maxOffsetSectorEnd;
            if (timingPos + 4 > data.Length) return;   // no/short timing region — ignore gracefully

            // Skip the 4-byte header (TimingFlags + TimingSize); the table follows.
            int tablePos = timingPos + 4;

            for (int s = 0; s < sectors.Length; s++)
            {
                StxSector sector = sectors[s];
                if (sector.IsRecordNotFound || !sector.HasVariableTime) continue;

                int tableLen = (sector.SectorSize / 16) * 2;   // 2 timing bytes per 16 data bytes
                if (tablePos + tableLen > data.Length) break;  // truncated — stop attaching

                byte[] timing = new byte[tableLen];
                Array.Copy(data, tablePos, timing, 0, tableLen);
                sector.SetTimingData(timing);
                tablePos += tableLen;
            }
        }

        /// <summary>
        /// Read the optional raw track image at <paramref name="trackDataBase"/>, decoding
        /// the size (and optional sync position) prefix per the track flags.
        /// </summary>
        private static byte[] ReadTrackImage(byte[] data, int trackDataBase, ushort flags, out int imageSize)
        {
            int sizePos;
            if ((flags & TrackFlagTrackImageSync) != 0)
            {
                // sync position (u16) + size (u16) + image bytes
                sizePos = trackDataBase + 2;
            }
            else
            {
                // size (u16) + image bytes
                sizePos = trackDataBase;
            }

            imageSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(sizePos));
            int imagePos = sizePos + 2;
            return ReadSlice(data, imagePos, imageSize, "track image");
        }

        /// <summary>
        /// Copy <paramref name="length"/> bytes from <paramref name="data"/> at
        /// <paramref name="offset"/>, throwing a descriptive exception on overrun.
        /// </summary>
        private static byte[] ReadSlice(byte[] data, int offset, int length, string what)
        {
            if (length < 0)
                throw new System.IO.InvalidDataException($"STX {what} has negative length {length}.");
            if (offset < 0 || offset + length > data.Length)
                throw new System.IO.InvalidDataException(
                    $"STX {what} [{offset}..{offset + length}) runs past end of file (len={data.Length}).");
            byte[] result = new byte[length];
            Array.Copy(data, offset, result, 0, length);
            return result;
        }
    }
}
