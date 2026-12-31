//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Disk II 5.25" GCR codec (16-sector / DOS 3.3 "6-and-2" format). Turns a
    /// flat sector image (a <c>.dsk</c> / <c>.do</c> / <c>.po</c> track of
    /// 16 × 256 bytes) into the raw nibble stream the Disk II read head produces,
    /// and decodes it back.
    ///
    /// <para>This is NOT the 3.5" Macintosh format in
    /// <c>Chips.Apple.FDD.AppleGcr</c> (524-byte sectors, zoned density). The
    /// 5.25" track is: 35 tracks × 16 sectors × 256 bytes; each sector on disk is
    /// a self-sync gap, an <b>address field</b> (<c>D5 AA 96</c> + 4-and-4 encoded
    /// volume/track/sector/checksum + <c>DE AA EB</c>), another gap, and a
    /// <b>data field</b> (<c>D5 AA AD</c> + 342 6-and-2 data nibbles + 1 checksum
    /// nibble + <c>DE AA EB</c>).</para>
    ///
    /// <para>Pure / host-independent so the round trip (sector → nibbles → sector)
    /// is unit-tested. The physical↔logical sector <b>interleave</b> and the exact
    /// read-pulse timing live in the Disk II card, not here.</para>
    /// </summary>
    public static class DiskIIGcr
    {
        /// <summary>Tracks on a standard 5.25" Apple disk.</summary>
        public const int Tracks = 35;
        /// <summary>Sectors per track (16-sector DOS 3.3 / ProDOS).</summary>
        public const int SectorsPerTrack = 16;
        /// <summary>User bytes per sector.</summary>
        public const int SectorSize = 256;
        /// <summary>Bytes in one track of the flat sector image.</summary>
        public const int TrackImageSize = SectorsPerTrack * SectorSize;   // 4096
        /// <summary>Bytes in a complete 35-track 16-sector flat image (a <c>.dsk</c>).</summary>
        public const int DiskImageSize = Tracks * TrackImageSize;         // 143360

        // 6-and-2 write table: 6-bit value (0..63) → legal disk byte. Same 64
        // values used by every Apple 6-and-2 format. (Local copy so this codec
        // has no cross-package dependency.)
        private static readonly byte[] WriteTable =
        {
            0x96, 0x97, 0x9A, 0x9B, 0x9D, 0x9E, 0x9F, 0xA6,
            0xA7, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB2, 0xB3,
            0xB4, 0xB5, 0xB6, 0xB7, 0xB9, 0xBA, 0xBB, 0xBC,
            0xBD, 0xBE, 0xBF, 0xCB, 0xCD, 0xCE, 0xCF, 0xD3,
            0xD6, 0xD7, 0xD9, 0xDA, 0xDB, 0xDC, 0xDD, 0xDE,
            0xDF, 0xE5, 0xE6, 0xE7, 0xE9, 0xEA, 0xEB, 0xEC,
            0xED, 0xEE, 0xEF, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6,
            0xF7, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE, 0xFF,
        };

        // Reverse: disk byte → 6-bit value (0xFF = illegal).
        private static readonly byte[] ReadTable = BuildReadTable();

        private const int DataNibbles = 342;          // 6-and-2 nibbles per sector
        private const int DataFieldLen = DataNibbles + 1; // + 1 checksum nibble

        /// <summary>Self-sync gap byte.</summary>
        public const byte Sync = 0xFF;

        private static byte[] BuildReadTable()
        {
            byte[] r = new byte[256];
            for (int i = 0; i < 256; i++) r[i] = 0xFF;
            for (int i = 0; i < WriteTable.Length; i++) r[WriteTable[i]] = (byte)i;
            return r;
        }

        // ── 4-and-4 (address-field) encoding ──────────────────────────────────

        /// <summary>Encode one byte as the Disk II 4-and-4 pair (odd bits, even bits).</summary>
        /// <param name="value">Byte to encode.</param>
        /// <param name="hi">Out: the "odd bits" disk byte.</param>
        /// <param name="lo">Out: the "even bits" disk byte.</param>
        public static void Encode44(byte value, out byte hi, out byte lo)
        {
            hi = (byte)((value >> 1) | 0xAA);
            lo = (byte)(value | 0xAA);
        }

        /// <summary>Decode a 4-and-4 pair back to the original byte.</summary>
        /// <param name="hi">The "odd bits" disk byte.</param>
        /// <param name="lo">The "even bits" disk byte.</param>
        /// <returns>The reconstructed byte.</returns>
        public static byte Decode44(byte hi, byte lo) => (byte)((hi << 1 | 1) & lo);

        // ── 6-and-2 sector data field ─────────────────────────────────────────

        /// <summary>
        /// Encode a 256-byte sector into the 343-byte 6-and-2 data field (342 data
        /// nibbles + 1 checksum nibble), as written between the <c>D5 AA AD</c>
        /// prologue and the <c>DE AA EB</c> epilogue.
        /// </summary>
        /// <param name="sector">256 source bytes.</param>
        /// <param name="outField">Destination span, length ≥ 343.</param>
        public static void EncodeSector(ReadOnlySpan<byte> sector, Span<byte> outField)
        {
            if (sector.Length < SectorSize) throw new ArgumentException("sector must be 256 bytes", nameof(sector));
            if (outField.Length < DataFieldLen) throw new ArgumentException("output must be ≥ 343 bytes", nameof(outField));

            // Build the 342 six-bit values: 256 "primary" (high 6 bits) at [86..341]
            // and 86 "secondary" (the low 2 bits of three bytes, bit-reversed).
            Span<byte> six = stackalloc byte[DataNibbles];
            for (int i = 0; i < SectorSize; i++) six[86 + i] = (byte)(sector[i] >> 2);

            for (int i = 0; i < 86; i++)
            {
                int b0 = Rev2(sector[i] & 3);
                int b1 = Rev2(sector[i + 86] & 3);
                int b2 = (i + 172 < SectorSize) ? Rev2(sector[i + 172] & 3) : 0;
                six[i] = (byte)(b0 | (b1 << 2) | (b2 << 4));
            }

            // XOR chain → write table; trailing checksum nibble is the last value.
            byte prev = 0;
            for (int i = 0; i < DataNibbles; i++)
            {
                outField[i] = WriteTable[(six[i] ^ prev) & 0x3F];
                prev = six[i];
            }
            outField[DataNibbles] = WriteTable[prev & 0x3F];
        }

        /// <summary>
        /// Decode a 343-byte 6-and-2 data field back into the 256-byte sector,
        /// verifying the trailing checksum nibble. Inverse of <see cref="EncodeSector"/>.
        /// </summary>
        /// <param name="field">≥ 343 disk bytes (342 data + 1 checksum).</param>
        /// <param name="outSector">Destination span ≥ 256 bytes.</param>
        /// <returns><c>true</c> when every nibble was legal and the checksum matched.</returns>
        public static bool TryDecodeSector(ReadOnlySpan<byte> field, Span<byte> outSector)
        {
            if (field.Length < DataFieldLen || outSector.Length < SectorSize) return false;

            Span<byte> six = stackalloc byte[DataNibbles];
            byte prev = 0;
            for (int i = 0; i < DataNibbles; i++)
            {
                byte d = ReadTable[field[i]];
                if (d == 0xFF) return false;
                byte v = (byte)(d ^ prev);
                six[i] = v;
                prev = v;
            }
            // Checksum nibble: decoded value must equal the running 'prev'.
            byte csum = ReadTable[field[DataNibbles]];
            if (csum == 0xFF || (byte)(csum ^ prev) != 0) return false;

            // Reassemble bytes from primary (high 6) + secondary (low 2).
            for (int i = 0; i < SectorSize; i++)
            {
                int hi6 = six[86 + i];
                int sec = six[i % 86];
                int shift = (i / 86) * 2;          // which 2-bit pair in the secondary byte
                int lo2 = Rev2((sec >> shift) & 3);
                outSector[i] = (byte)((hi6 << 2) | lo2);
            }
            return true;
        }

        // ── Full-track nibble stream ──────────────────────────────────────────

        /// <summary>
        /// Encode one physical track into its raw GCR nibble stream. Physical
        /// sectors 0..15 are written in order; each physical sector's data comes
        /// from the logical sector given by <paramref name="physicalToLogical"/>
        /// (the DOS-3.3 or ProDOS interleave) within <paramref name="trackImage"/>.
        /// </summary>
        /// <param name="trackImage">4096 bytes = 16 logical sectors × 256.</param>
        /// <param name="track">Physical track number (0..34).</param>
        /// <param name="volume">Disk volume number (DOS 3.3 default 254).</param>
        /// <param name="physicalToLogical">16-entry physical→logical sector map.</param>
        /// <returns>The track's GCR byte buffer.</returns>
        public static byte[] EncodeTrack(ReadOnlySpan<byte> trackImage, int track, int volume, int[] physicalToLogical)
        {
            // Per sector: 40 sync + addr(3+8+3=14) + 8 sync + data(3+343+3=349) = 411.
            const int gapA = 40, gapB = 8;
            int perSector = gapA + 14 + gapB + (3 + DataFieldLen + 3);
            byte[] buf = new byte[SectorsPerTrack * perSector];
            int p = 0;

            Span<byte> field = stackalloc byte[DataFieldLen];

            for (int phys = 0; phys < SectorsPerTrack; phys++)
            {
                for (int i = 0; i < gapA; i++) buf[p++] = Sync;

                // Address field: D5 AA 96, vol/track/sector/checksum (4-and-4), DE AA EB.
                buf[p++] = 0xD5; buf[p++] = 0xAA; buf[p++] = 0x96;
                byte chk = (byte)(volume ^ track ^ phys);
                Encode44((byte)volume, out byte vh, out byte vl); buf[p++] = vh; buf[p++] = vl;
                Encode44((byte)track, out byte th, out byte tl); buf[p++] = th; buf[p++] = tl;
                Encode44((byte)phys, out byte sh, out byte sl); buf[p++] = sh; buf[p++] = sl;
                Encode44(chk, out byte ch, out byte cl); buf[p++] = ch; buf[p++] = cl;
                buf[p++] = 0xDE; buf[p++] = 0xAA; buf[p++] = 0xEB;

                for (int i = 0; i < gapB; i++) buf[p++] = Sync;

                // Data field: D5 AA AD, 343 nibbles, DE AA EB.
                int logical = physicalToLogical[phys];
                EncodeSector(trackImage.Slice(logical * SectorSize, SectorSize), field);
                buf[p++] = 0xD5; buf[p++] = 0xAA; buf[p++] = 0xAD;
                for (int i = 0; i < DataFieldLen; i++) buf[p++] = field[i];
                buf[p++] = 0xDE; buf[p++] = 0xAA; buf[p++] = 0xEB;
            }

            return buf;
        }

        /// <summary>
        /// Encodes one physical track as the bit stream a drive leaves on the disk, most significant
        /// bit first.
        /// </summary>
        /// <remarks>
        /// <para>The fields are the ones <see cref="EncodeTrack"/> writes: the address field (D5 AA 96,
        /// volume, track, sector and checksum in 4-and-4, DE AA EB) and the data field (D5 AA AD,
        /// 343 nibbles, DE AA EB), physical sectors 0 to 15 in order.</para>
        /// <para>Every sync byte is FF followed by two zero bits, 10 bit cells in all. That is what
        /// lets the card's sequencer fall into step with the bytes after any number of them; every
        /// other byte is 8 cells.</para>
        /// <para>The gaps are shorter than <see cref="EncodeTrack"/>'s so the whole track fits one
        /// turn of a real disk: 300 rpm is 200 ms a turn, which is 50,000 cells of 4 microseconds.
        /// Per sector there are 17 sync bytes, the address field (14 bytes), 5 sync bytes and the
        /// data field (349 bytes), so the track is 16 x (170 + 112 + 50 + 2792) = 49,984 cells.</para>
        /// </remarks>
        /// <param name="trackImage">
        /// 4096 bytes: 16 logical sectors of 256.
        /// </param>
        /// <param name="track">
        /// The physical track number (0 to 34).
        /// </param>
        /// <param name="volume">
        /// The disk volume number written into each address field.
        /// </param>
        /// <param name="physicalToLogical">
        /// The 16-entry physical to logical sector map.
        /// </param>
        /// <param name="bitCount">
        /// Set to the number of bit cells on the track.
        /// </param>
        /// <returns>
        /// The track's bits, eight to a byte, most significant first.
        /// </returns>
        public static byte[] EncodeTrackBits(ReadOnlySpan<byte> trackImage, int track, int volume, int[] physicalToLogical, out int bitCount)
        {
            const int SyncBefore = 17, SyncBetween = 5, SyncCells = 10, ByteCells = 8;
            int perSector = (SyncBefore + SyncBetween) * SyncCells + (14 + 3 + DataFieldLen + 3) * ByteCells;
            byte[] bits = new byte[(SectorsPerTrack * perSector + 7) / 8];
            int at = 0;

            Span<byte> field = stackalloc byte[DataFieldLen];

            for (int phys = 0; phys < SectorsPerTrack; phys++)
            {
                for (int i = 0; i < SyncBefore; i++) PutBits(bits, ref at, Sync, SyncCells);

                PutBits(bits, ref at, 0xD5, ByteCells); PutBits(bits, ref at, 0xAA, ByteCells); PutBits(bits, ref at, 0x96, ByteCells);
                byte chk = (byte)(volume ^ track ^ phys);
                Encode44((byte)volume, out byte vh, out byte vl); PutBits(bits, ref at, vh, ByteCells); PutBits(bits, ref at, vl, ByteCells);
                Encode44((byte)track, out byte th, out byte tl); PutBits(bits, ref at, th, ByteCells); PutBits(bits, ref at, tl, ByteCells);
                Encode44((byte)phys, out byte sh, out byte sl); PutBits(bits, ref at, sh, ByteCells); PutBits(bits, ref at, sl, ByteCells);
                Encode44(chk, out byte ch, out byte cl); PutBits(bits, ref at, ch, ByteCells); PutBits(bits, ref at, cl, ByteCells);
                PutBits(bits, ref at, 0xDE, ByteCells); PutBits(bits, ref at, 0xAA, ByteCells); PutBits(bits, ref at, 0xEB, ByteCells);

                for (int i = 0; i < SyncBetween; i++) PutBits(bits, ref at, Sync, SyncCells);

                int logical = physicalToLogical[phys];
                EncodeSector(trackImage.Slice(logical * SectorSize, SectorSize), field);
                PutBits(bits, ref at, 0xD5, ByteCells); PutBits(bits, ref at, 0xAA, ByteCells); PutBits(bits, ref at, 0xAD, ByteCells);
                for (int i = 0; i < DataFieldLen; i++) PutBits(bits, ref at, field[i], ByteCells);
                PutBits(bits, ref at, 0xDE, ByteCells); PutBits(bits, ref at, 0xAA, ByteCells); PutBits(bits, ref at, 0xEB, ByteCells);
            }

            bitCount = at;
            return bits;
        }

        /// <summary>
        /// Reads the sectors back from the bits of a track, the way the card and DOS do: a byte is ready when its
        /// highest bit is a 1, an address field says which sector follows, and the data must fit its checksum.
        /// </summary>
        /// <param name="disk">The disk.</param>
        /// <param name="trackIndex">The track's index on it.</param>
        /// <param name="track">The track number that must stand in the address fields.</param>
        /// <param name="sectors">Gets the 16 sectors in their physical order, 256 bytes each.</param>
        /// <returns>A bit for every sector that was read, bit 0 for physical sector 0.</returns>
        public static int DecodeTrack(WozImage disk, int trackIndex, int track, Span<byte> sectors)
        {
            // Two turns, so a sector that lies over the start of the track is whole in the second.
            int bits = disk.BitCount(trackIndex);
            byte[] bytes = new byte[(2 * bits) / 8];
            int count = 0;
            int value = 0;
            for (int i = 0; i < 2 * bits; i++)
            {
                value = (value << 1) | disk.Bit(trackIndex, i % bits);
                if (value < 0x80) continue;
                bytes[count++] = (byte)value;
                value = 0;
            }

            const int AddressFieldLength = 11;      // the mark and four pairs of bytes
            const int LongestGap = 64;              // DOS looks for the data mark in the next 32 bytes
            int read = 0;
            for (int i = 0; i + AddressFieldLength < count; i++)
            {
                if (bytes[i] != 0xD5 || bytes[i + 1] != 0xAA || bytes[i + 2] != 0x96) continue;
                byte volume = Decode44(bytes[i + 3], bytes[i + 4]);
                byte trackNumber = Decode44(bytes[i + 5], bytes[i + 6]);
                byte sector = Decode44(bytes[i + 7], bytes[i + 8]);
                byte checksum = Decode44(bytes[i + 9], bytes[i + 10]);
                if ((volume ^ trackNumber ^ sector) != checksum || trackNumber != track || sector >= SectorsPerTrack) continue;

                for (int d = i + AddressFieldLength; d < i + AddressFieldLength + LongestGap; d++)
                {
                    if (d + 3 + DataFieldLen > count) break;
                    if (bytes[d] != 0xD5 || bytes[d + 1] != 0xAA) continue;
                    if (bytes[d + 2] != 0xAD) break;    // the address field of the next sector
                    if (TryDecodeSector(bytes.AsSpan(d + 3, DataFieldLen), sectors.Slice(sector * SectorSize, SectorSize)))
                    {
                        read |= 1 << sector;
                    }
                    break;
                }
            }
            return read;
        }

        /// <summary>DOS 3.3 physical→logical sector interleave (for <c>.dsk</c> / <c>.do</c> images).</summary>
        public static readonly int[] Dos33Interleave =
            { 0, 7, 14, 6, 13, 5, 12, 4, 11, 3, 10, 2, 9, 1, 8, 15 };

        /// <summary>ProDOS physical→logical sector interleave (for <c>.po</c> images).</summary>
        public static readonly int[] ProdosInterleave =
            { 0, 8, 1, 9, 2, 10, 3, 11, 4, 12, 5, 13, 6, 14, 7, 15 };

        // Write one byte as bit cells, most significant bit first; cells past the eighth are zero
        // (a sync byte's two trailing zeros).
        private static void PutBits(byte[] bits, ref int at, byte value, int cells)
        {
            for (int b = 7; b >= 0; b--)
            {
                if (((value >> b) & 1) != 0)
                {
                    bits[at >> 3] |= (byte)(0x80 >> (at & 7));
                }
                at++;
            }
            at += cells - 8;
        }

        // Reverse the low 2 bits of a value (0..3).
        private static int Rev2(int v) => ((v & 1) << 1) | ((v >> 1) & 1);
    }
}
