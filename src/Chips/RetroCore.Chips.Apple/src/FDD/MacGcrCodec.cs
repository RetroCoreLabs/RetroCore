//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Apple.FDD
{
    /// <summary>
    /// The Macintosh 3.5-inch GCR disk format: the 6-and-2 nibble code, the sector checksum,
    /// the address and data fields, and the five speed zones. Written from Apple's description
    /// of the format (SWIM Chip User's Reference, "GCR Encoding" and "GCR Track Format";
    /// Inside Macintosh III, "The Disk Interface"). See the specification note
    /// <c>MAC-FLOPPY-IWM-SWIM-SONY-SPEC-NOTES.md</c> in the shared hardware docs.
    /// </summary>
    /// <remarks>
    /// <para><b>Byte-stream view</b></para>
    /// The controller groups the serial bits into bytes whose top bit is set, so a track is
    /// modelled here as the sequence of bytes the controller's data register would deliver. A
    /// self-sync byte (eight 1 bits and two 0 bits on the disk) arrives as <c>$FF</c>, because
    /// the two zeros are what the chip drops while finding the byte boundary.
    /// <para><b>Sector layout</b></para>
    /// Six self-sync bytes, the address mark <c>D5 AA 96</c>, five address nibbles (track low
    /// six bits; sector; side bit and the track's high bits; format byte; checksum), the
    /// bit-slip bytes <c>DE AA</c>, a gap, six self-sync bytes, the data mark <c>D5 AA AD</c>,
    /// the sector nibble, 699 data nibbles for the 12 tag bytes and 512 data bytes, the three
    /// checksum bytes as four more nibbles, the bit-slip bytes <c>DE AA</c>, and the gap to the next sector.
    /// </remarks>
    public static class MacGcrCodec
    {
        #region Constants

        /// <summary>Tag bytes stored with every sector.</summary>
        public const int TagBytes = 12;

        /// <summary>Data bytes in every sector.</summary>
        public const int SectorBytes = 512;

        /// <summary>Tag plus data bytes that the data field carries.</summary>
        public const int SectorPayloadBytes = TagBytes + SectorBytes;

        /// <summary>Nibbles for the payload: four per full group of three bytes, three for the final two bytes.</summary>
        public const int PayloadNibbles = 699;

        /// <summary>Nibbles for the three checksum bytes: one group of three bytes takes four nibbles.</summary>
        public const int ChecksumNibbles = 4;

        /// <summary>Nibbles in the data field after the sector nibble: payload plus checksum.</summary>
        public const int DataFieldNibbles = PayloadNibbles + ChecksumNibbles;

        /// <summary>Tracks per side on an 800K disk.</summary>
        public const int TracksPerSide = 80;

        /// <summary>Self-sync bytes written before each mark.</summary>
        public const int SyncBytesBeforeMark = 6;

        /// <summary>
        /// Gap bytes after the address field's bit-slip bytes, before the data field's sync bytes.
        /// </summary>
        public const int GapAfterAddress = 10;

        /// <summary>
        /// Gap bytes after the data field's bit-slip bytes, before the next sector. Together with
        /// <see cref="GapAfterAddress"/> this makes a sector slot 794 bytes long, so a track's byte
        /// count at the controller's byte rate gives the drive's rotation time per speed zone
        /// (about 152 ms on the outer zone, 102 ms on the inner one), which is what the driver sees
        /// on the tachometer. The format description leaves the gap length open.
        /// </summary>
        public const int GapAfterData = 53;

        /// <summary>What a self-sync byte looks like in the byte stream.</summary>
        public const byte SyncByte = 0xFF;

        /// <summary>First mark byte of both the address and the data mark.</summary>
        public const byte Mark1 = 0xD5;

        /// <summary>Second mark byte of both marks.</summary>
        public const byte Mark2 = 0xAA;

        /// <summary>Third byte of the address mark.</summary>
        public const byte AddressMark3 = 0x96;

        /// <summary>Third byte of the data mark.</summary>
        public const byte DataMark3 = 0xAD;

        /// <summary>First bit-slip byte after a field.</summary>
        public const byte BitSlip1 = 0xDE;

        /// <summary>Second bit-slip byte after a field.</summary>
        public const byte BitSlip2 = 0xAA;

        /// <summary>Format byte written in the address field of a two-sided 800K disk.</summary>
        public const byte FormatTwoSided = 0x22;

        /// <summary>Format byte written in the address field of a one-sided 400K disk.</summary>
        public const byte FormatOneSided = 0x02;

        /// <summary>
        /// The 64 disk bytes that carry six-bit values 0 to 63, in order. Every one has its top bit
        /// set and at most one pair of adjacent zeros; <c>$D5</c> and <c>$AA</c> are kept for marks.
        /// </summary>
        private static readonly byte[] NibbleToDiskByte =
        {
            0x96, 0x97, 0x9A, 0x9B, 0x9D, 0x9E, 0x9F, 0xA6, 0xA7, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB2, 0xB3,
            0xB4, 0xB5, 0xB6, 0xB7, 0xB9, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xCB, 0xCD, 0xCE, 0xCF, 0xD3,
            0xD6, 0xD7, 0xD9, 0xDA, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE5, 0xE6, 0xE7, 0xE9, 0xEA, 0xEB, 0xEC,
            0xED, 0xEE, 0xEF, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE, 0xFF,
        };

        /// <summary>Reverse of <see cref="NibbleToDiskByte"/>; <c>0xFF</c> marks a byte that carries no value.</summary>
        private static readonly byte[] DiskByteToNibble = BuildReverseTable();

        #endregion Constants

        #region Public methods

        /// <summary>
        /// Sectors on a track: the five speed zones of the Sony drive.
        /// </summary>
        /// <param name="track">
        /// Track number, 0 to 79.
        /// </param>
        /// <returns>
        /// 12 for tracks 0-15, 11 for 16-31, 10 for 32-47, 9 for 48-63, 8 for 64-79.
        /// </returns>
        public static int SectorsPerTrack(int track)
        {
            if (track < 0 || track >= TracksPerSide) throw new ArgumentOutOfRangeException(nameof(track));
            return 12 - (track >> 4);
        }

        /// <summary>
        /// Number of sectors that precede a track in the image: the image stores the tracks in order
        /// and, on a two-sided disk, side 0 of a track before side 1 of the same track.
        /// </summary>
        /// <param name="track">
        /// Track number, 0 to 79.
        /// </param>
        /// <param name="side">
        /// 0 or 1.
        /// </param>
        /// <param name="sides">
        /// 1 or 2.
        /// </param>
        /// <returns>
        /// The sector index of this track's first sector.
        /// </returns>
        public static int SectorsBefore(int track, int side, int sides)
        {
            if (sides != 1 && sides != 2) throw new ArgumentOutOfRangeException(nameof(sides));
            if (side < 0 || side >= sides) throw new ArgumentOutOfRangeException(nameof(side));
            int before = 0;
            for (int t = 0; t < track; t++)
            {
                before += SectorsPerTrack(t) * sides;
            }
            if (side == 1) before += SectorsPerTrack(track);
            return before;
        }

        /// <summary>
        /// Disk byte for a six-bit value.
        /// </summary>
        /// <param name="value">
        /// 0 to 63.
        /// </param>
        /// <returns>
        /// The disk byte.
        /// </returns>
        public static byte Encode6(int value) => NibbleToDiskByte[value & 0x3F];

        /// <summary>
        /// Six-bit value of a disk byte.
        /// </summary>
        /// <param name="diskByte">
        /// A byte read from the disk.
        /// </param>
        /// <returns>
        /// 0 to 63, or -1 when the byte carries no value (a mark, a sync byte or garbage).
        /// </returns>
        public static int Decode6(byte diskByte)
        {
            byte v = DiskByteToNibble[diskByte];
            return v == 0xFF ? -1 : v;
        }

        /// <summary>
        /// The five address nibbles of a sector, as disk bytes.
        /// </summary>
        /// <param name="track">
        /// Track number, 0 to 79.
        /// </param>
        /// <param name="sector">
        /// Sector number on the track.
        /// </param>
        /// <param name="side">
        /// 0 or 1.
        /// </param>
        /// <param name="format">
        /// Format byte, <see cref="FormatTwoSided"/> or <see cref="FormatOneSided"/>.
        /// </param>
        /// <param name="destination">
        /// Receives five bytes.
        /// </param>
        public static void EncodeAddressField(int track, int sector, int side, byte format, Span<byte> destination)
        {
            int trackLow = track & 0x3F;
            int sideAndHigh = ((side & 1) << 5) | ((track >> 6) & 0x1F);
            int fmt = format & 0x3F;
            int sec = sector & 0x3F;
            destination[0] = Encode6(trackLow);
            destination[1] = Encode6(sec);
            destination[2] = Encode6(sideAndHigh);
            destination[3] = Encode6(fmt);
            destination[4] = Encode6(trackLow ^ sec ^ sideAndHigh ^ fmt);
        }

        /// <summary>
        /// Read the five address nibbles of a sector.
        /// </summary>
        /// <param name="source">
        /// Five disk bytes after the address mark.
        /// </param>
        /// <param name="track">
        /// The track number.
        /// </param>
        /// <param name="sector">
        /// The sector number.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <param name="format">
        /// The format byte.
        /// </param>
        /// <returns>
        /// True when every byte carries a value and the checksum nibble matches.
        /// </returns>
        public static bool DecodeAddressField(ReadOnlySpan<byte> source, out int track, out int sector, out int side, out byte format)
        {
            int t = Decode6(source[0]);
            int s = Decode6(source[1]);
            int sh = Decode6(source[2]);
            int f = Decode6(source[3]);
            int c = Decode6(source[4]);
            track = 0;
            sector = 0;
            side = 0;
            format = 0;
            if (t < 0 || s < 0 || sh < 0 || f < 0 || c < 0) return false;
            if ((t ^ s ^ sh ^ f) != c) return false;
            track = t | ((sh & 0x1F) << 6);
            sector = s;
            side = (sh >> 5) & 1;
            format = (byte)f;
            return true;
        }

        /// <summary>
        /// Encode a sector's 12 tag bytes and 512 data bytes into the 703 disk bytes of the data
        /// field (after the sector nibble): 699 payload nibbles, then the three checksum bytes as
        /// four nibbles.
        /// </summary>
        /// <param name="tags">
        /// Twelve tag bytes.
        /// </param>
        /// <param name="data">
        /// 512 data bytes.
        /// </param>
        /// <param name="destination">
        /// Receives <see cref="DataFieldNibbles"/> bytes.
        /// </param>
        public static void EncodeDataField(ReadOnlySpan<byte> tags, ReadOnlySpan<byte> data, Span<byte> destination)
        {
            if (tags.Length != TagBytes) throw new ArgumentException("twelve tag bytes expected", nameof(tags));
            if (data.Length != SectorBytes) throw new ArgumentException("512 data bytes expected", nameof(data));
            if (destination.Length < DataFieldNibbles) throw new ArgumentException("703 bytes needed", nameof(destination));

            Span<byte> payload = stackalloc byte[SectorPayloadBytes];
            tags.CopyTo(payload);
            data.CopyTo(payload.Slice(TagBytes));

            // Apple's checksum, write direction: three running sums with a carry that rotates
            // through sum C. Each payload byte is exclusive-ored with the sum it is not added to
            // before it goes to disk.
            int sumA = 0, sumB = 0, sumC = 0;
            int carry = 0;
            int outPos = 0;
            int inPos = 0;
            while (inPos < SectorPayloadBytes)
            {
                int remaining = SectorPayloadBytes - inPos;
                int byteA = payload[inPos];
                int byteB = payload[inPos + 1];
                int byteC = remaining >= 3 ? payload[inPos + 2] : 0;

                sumA += byteA + carry;
                carry = (sumA >> 8) & 1;
                sumA &= 0xFF;
                byteA ^= sumC;

                sumB += byteB + carry;
                carry = (sumB >> 8) & 1;
                sumB &= 0xFF;
                byteB ^= sumA;

                if (remaining >= 3)
                {
                    sumC += byteC + carry;
                    carry = (sumC >> 8) & 1;
                    sumC &= 0xFF;
                    byteC ^= sumB;

                    // Rotate sum C left one bit, not through the carry; its old top bit becomes the carry.
                    carry = (sumC >> 7) & 1;
                    sumC = ((sumC << 1) | carry) & 0xFF;

                    destination[outPos++] = Encode6(((byteA & 0xC0) >> 2) | ((byteB & 0xC0) >> 4) | ((byteC & 0xC0) >> 6));
                    destination[outPos++] = Encode6(byteA & 0x3F);
                    destination[outPos++] = Encode6(byteB & 0x3F);
                    destination[outPos++] = Encode6(byteC & 0x3F);
                    inPos += 3;
                }
                else
                {
                    // The final group holds two bytes: its top-bit nibble and two data nibbles.
                    destination[outPos++] = Encode6(((byteA & 0xC0) >> 2) | ((byteB & 0xC0) >> 4));
                    destination[outPos++] = Encode6(byteA & 0x3F);
                    destination[outPos++] = Encode6(byteB & 0x3F);
                    inPos += 2;
                }
            }

            // The three sums follow as one more group.
            destination[outPos++] = Encode6(((sumA & 0xC0) >> 2) | ((sumB & 0xC0) >> 4) | ((sumC & 0xC0) >> 6));
            destination[outPos++] = Encode6(sumA & 0x3F);
            destination[outPos++] = Encode6(sumB & 0x3F);
            destination[outPos++] = Encode6(sumC & 0x3F);
        }

        /// <summary>
        /// Decode the 703 disk bytes of a data field back into 12 tag bytes and 512 data bytes.
        /// </summary>
        /// <param name="source">
        /// <see cref="DataFieldNibbles"/> disk bytes after the sector nibble.
        /// </param>
        /// <param name="tags">
        /// Receives twelve bytes.
        /// </param>
        /// <param name="data">
        /// Receives 512 bytes.
        /// </param>
        /// <returns>
        /// True when every byte carried a value and the three checksum bytes match.
        /// </returns>
        public static bool DecodeDataField(ReadOnlySpan<byte> source, Span<byte> tags, Span<byte> data)
        {
            if (source.Length < DataFieldNibbles) throw new ArgumentException("703 bytes expected", nameof(source));
            if (tags.Length != TagBytes) throw new ArgumentException("twelve tag bytes expected", nameof(tags));
            if (data.Length != SectorBytes) throw new ArgumentException("512 data bytes expected", nameof(data));

            Span<byte> payload = stackalloc byte[SectorPayloadBytes];
            int sumA = 0, sumB = 0, sumC = 0;
            int carry = 0;
            int inPos = 0;
            int outPos = 0;
            while (outPos < SectorPayloadBytes)
            {
                int remaining = SectorPayloadBytes - outPos;
                int top = Decode6(source[inPos++]);
                int a = Decode6(source[inPos++]);
                int b = Decode6(source[inPos++]);
                int c = remaining >= 3 ? Decode6(source[inPos++]) : 0;
                if (top < 0 || a < 0 || b < 0 || c < 0) return false;

                int byteA = a | ((top & 0x30) << 2);
                int byteB = b | ((top & 0x0C) << 4);
                int byteC = c | ((top & 0x03) << 6);

                // Apple's checksum, read direction: undo the rotation first, then the three steps.
                carry = (sumC >> 7) & 1;
                sumC = ((sumC << 1) | carry) & 0xFF;

                byteA ^= sumC;
                sumA += byteA + carry;
                carry = (sumA >> 8) & 1;
                sumA &= 0xFF;

                byteB ^= sumA;
                sumB += byteB + carry;
                carry = (sumB >> 8) & 1;
                sumB &= 0xFF;

                payload[outPos++] = (byte)byteA;
                payload[outPos++] = (byte)byteB;
                if (remaining >= 3)
                {
                    byteC ^= sumB;
                    sumC += byteC + carry;
                    carry = (sumC >> 8) & 1;
                    sumC &= 0xFF;
                    payload[outPos++] = (byte)byteC;
                }
            }

            int ctop = Decode6(source[inPos++]);
            int ca = Decode6(source[inPos++]);
            int cb = Decode6(source[inPos++]);
            int cc = Decode6(source[inPos]);
            if (ctop < 0 || ca < 0 || cb < 0 || cc < 0) return false;
            int readA = ca | ((ctop & 0x30) << 2);
            int readB = cb | ((ctop & 0x0C) << 4);
            int readC = cc | ((ctop & 0x03) << 6);

            payload.Slice(0, TagBytes).CopyTo(tags);
            payload.Slice(TagBytes).CopyTo(data);
            return readA == sumA && readB == sumB && readC == sumC;
        }

        /// <summary>
        /// Bytes a whole track occupies in the byte-stream model, for a given sector count.
        /// </summary>
        /// <param name="sectors">
        /// Sectors on the track.
        /// </param>
        /// <returns>
        /// The track length in bytes.
        /// </returns>
        public static int TrackBytes(int sectors) => sectors * SectorTrackBytes;

        /// <summary>
        /// Longest track in bytes (a 12-sector track).
        /// </summary>
        /// <returns>
        /// The byte count.
        /// </returns>
        public static int MaxTrackBytes() => TrackBytes(12);

        /// <summary>
        /// The sector at a place on the track. Two sectors in a row have one other between them, so the
        /// driver has the time of a sector to put one away before the next comes.
        /// </summary>
        /// <remarks>
        /// This is the order in which the disk drivers in the ROMs of the Macintosh Plus, SE and IIci format
        /// all five zones on both sides (measured). An image file does not say in which order its disk was
        /// formatted, so every image gets this one.
        /// </remarks>
        /// <param name="place">
        /// Place on the track, 0 to <paramref name="sectors"/> - 1.
        /// </param>
        /// <param name="sectors">
        /// Sectors on the track.
        /// </param>
        /// <returns>
        /// The sector number.
        /// </returns>
        public static int SectorAt(int place, int sectors) => (place & 1) == 0 ? place / 2 : (sectors + 1) / 2 + place / 2;

        /// <summary>
        /// Where the last nibble of a sector's data field is on a track that <see cref="BuildTrack(int, int, byte, ReadOnlySpan{byte}, ReadOnlySpan{byte}, Span{byte})"/> made.
        /// </summary>
        /// <param name="track">
        /// Track number, 0 to 79.
        /// </param>
        /// <param name="sector">
        /// Sector number on the track.
        /// </param>
        /// <returns>
        /// Position in the track's bytes.
        /// </returns>
        public static int LastDataNibble(int track, int sector)
        {
            int sectors = SectorsPerTrack(track);
            if (sector < 0 || sector >= sectors) throw new ArgumentOutOfRangeException(nameof(sector));
            int upperHalf = (sectors + 1) / 2;
            int place = sector < upperHalf ? sector * 2 : (sector - upperHalf) * 2 + 1;
            return TrackBytes(place + 1) - GapAfterData - BitSlipBytes - 1;
        }

        /// <summary>
        /// Build one whole track in the byte-stream model from the sectors' tags and payloads.
        /// </summary>
        /// <param name="track">
        /// Track number, 0 to 79.
        /// </param>
        /// <param name="side">
        /// 0 or 1.
        /// </param>
        /// <param name="format">
        /// Format byte for the address fields.
        /// </param>
        /// <param name="sectorTags">
        /// Twelve tag bytes per sector, consecutive (all zero on a raw image).
        /// </param>
        /// <param name="sectorData">
        /// 512 data bytes per sector, consecutive, by sector number.
        /// </param>
        /// <param name="destination">
        /// Receives <see cref="TrackBytes"/> bytes for the track's sector count.
        /// </param>
        /// <returns>
        /// The number of bytes written.
        /// </returns>
        public static int BuildTrack(int track, int side, byte format, ReadOnlySpan<byte> sectorTags, ReadOnlySpan<byte> sectorData, Span<byte> destination)
        {
            return BuildTrack(track, side, format, sectorTags, sectorData, destination, Span<bool>.Empty);
        }

        /// <summary>
        /// Build one whole track in the byte-stream model, and say which of its bytes are
        /// self-sync bytes. On the disk a self-sync byte is ten bits long, the eight ones of
        /// <c>$FF</c> and two zero bits, so the controller can tell a sync field from a data
        /// byte that happens to be <c>$FF</c>; the byte stream alone cannot, hence the mask.
        /// </summary>
        /// <param name="track">
        /// Track number, 0 to 79.
        /// </param>
        /// <param name="side">
        /// 0 or 1.
        /// </param>
        /// <param name="format">
        /// Format byte for the address fields.
        /// </param>
        /// <param name="sectorTags">
        /// Twelve tag bytes per sector, consecutive (all zero on a raw image).
        /// </param>
        /// <param name="sectorData">
        /// 512 data bytes per sector, consecutive, by sector number.
        /// </param>
        /// <param name="destination">
        /// Receives <see cref="TrackBytes"/> bytes for the track's sector count.
        /// </param>
        /// <param name="isSync">
        /// Receives true for every self-sync and gap byte and false for every other byte, when
        /// not empty; must then be at least as long as <paramref name="destination"/>.
        /// </param>
        /// <returns>
        /// The number of bytes written.
        /// </returns>
        public static int BuildTrack(int track, int side, byte format, ReadOnlySpan<byte> sectorTags, ReadOnlySpan<byte> sectorData, Span<byte> destination, Span<bool> isSync)
        {
            int sectors = SectorsPerTrack(track);
            if (sectorTags.Length < sectors * TagBytes) throw new ArgumentException("tags for every sector expected", nameof(sectorTags));
            if (sectorData.Length < sectors * SectorBytes) throw new ArgumentException("data for every sector expected", nameof(sectorData));
            if (destination.Length < TrackBytes(sectors)) throw new ArgumentException("track buffer too small", nameof(destination));
            bool mask = !isSync.IsEmpty;
            if (mask && isSync.Length < destination.Length) throw new ArgumentException("sync mask shorter than the track buffer", nameof(isSync));
            if (mask) isSync.Slice(0, TrackBytes(sectors)).Clear();

            int pos = 0;
            Span<byte> address = stackalloc byte[5];
            for (int place = 0; place < sectors; place++)
            {
                int sector = SectorAt(place, sectors);
                // Address field.
                for (int i = 0; i < SyncBytesBeforeMark; i++) { if (mask) isSync[pos] = true; destination[pos++] = SyncByte; }
                destination[pos++] = Mark1;
                destination[pos++] = Mark2;
                destination[pos++] = AddressMark3;
                EncodeAddressField(track, sector, side, format, address);
                for (int i = 0; i < 5; i++) destination[pos++] = address[i];
                destination[pos++] = BitSlip1;
                destination[pos++] = BitSlip2;
                for (int i = 0; i < GapAfterAddress; i++) { if (mask) isSync[pos] = true; destination[pos++] = SyncByte; }

                // Data field.
                for (int i = 0; i < SyncBytesBeforeMark; i++) { if (mask) isSync[pos] = true; destination[pos++] = SyncByte; }
                destination[pos++] = Mark1;
                destination[pos++] = Mark2;
                destination[pos++] = DataMark3;
                destination[pos++] = Encode6(sector);
                EncodeDataField(sectorTags.Slice(sector * TagBytes, TagBytes),
                                sectorData.Slice(sector * SectorBytes, SectorBytes),
                                destination.Slice(pos, DataFieldNibbles));
                pos += DataFieldNibbles;
                destination[pos++] = BitSlip1;
                destination[pos++] = BitSlip2;
                for (int i = 0; i < GapAfterData; i++) { if (mask) isSync[pos] = true; destination[pos++] = SyncByte; }
            }
            return pos;
        }

        #endregion Public methods

        #region Private methods

        /// <summary>Bit-slip bytes after a field, <see cref="BitSlip1"/> and <see cref="BitSlip2"/>.</summary>
        private const int BitSlipBytes = 2;

        /// <summary>Bytes one sector occupies in the byte-stream model, both fields and gaps included.</summary>
        private const int SectorTrackBytes =
            SyncBytesBeforeMark + 3 + 5 + BitSlipBytes + GapAfterAddress +
            SyncBytesBeforeMark + 3 + 1 + DataFieldNibbles + BitSlipBytes + GapAfterData;

        private static byte[] BuildReverseTable()
        {
            byte[] table = new byte[256];
            for (int i = 0; i < table.Length; i++) table[i] = 0xFF;
            for (int v = 0; v < NibbleToDiskByte.Length; v++) table[NibbleToDiskByte[v]] = (byte)v;
            return table;
        }

        #endregion Private methods
    }
}
