//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The Commodore 1541/1571 <b>GCR</b> (Group Coded Recording) codec — the 4-bit→5-bit
    /// "5-and-7" encoding the disk controller uses to write data to the magnetic surface and
    /// the read head reads back, plus the sector-level framing (sync, header block, data block)
    /// that makes up one physical sector on a GCR track.
    /// </summary>
    /// <remarks>
    /// <para><b>Why GCR.</b> A floppy read channel cannot reliably recover a long run of "0"
    /// flux transitions, and the controller reserves a run of ten consecutive "1" bits as the
    /// SYNC mark. GCR maps each 4-bit nibble to a 5-bit code chosen so that no code has more
    /// than two consecutive zeros and no pair of codes produces more than eight consecutive
    /// ones — so real data can never accidentally look like a SYNC. Four data bytes (8 nibbles)
    /// therefore become five GCR bytes (8 × 5 = 40 bits).</para>
    ///
    /// <para><b>Where the facts come from.</b> The 16-entry nibble table is the one the drive
    /// ROM itself encodes with: 1541-II ROM 251968-03, 16 bytes at <c>$F77F</c> (checked byte
    /// for byte). The framing (header = <c>$08, checksum, sector, track</c> then
    /// <c>id2, id1, $0F, $0F</c>; data = <c>$07</c> + 256 bytes + XOR checksum) is what the
    /// same ROM's format routine builds and writes (<c>$FC3F-$FD0C</c>), and the real ROMs
    /// read and write tracks framed this way in <c>LleDriveWriteTests</c>.</para>
    ///
    /// <para><b>Header checksum</b> = <c>sector XOR track XOR id2 XOR id1</c>.
    /// <b>Data checksum</b> = XOR of all 256 data bytes. Both verified against
    /// <c>gcr.c:gcr_convert_sector_to_GCR()</c> and <c>gcr_read_sector()</c>.</para>
    /// </remarks>
    public static class GcrCodec
    {
        /// <summary>
        /// Forward GCR table: nibble (0..15) → 5-bit code. The same 16 values as the drive ROM's
        /// own table (1541-II ROM 251968-03 at <c>$F77F</c>).
        /// </summary>
        private static readonly byte[] NibbleToGcr =
        {
            0x0A, 0x0B, 0x12, 0x13,
            0x0E, 0x0F, 0x16, 0x17,
            0x09, 0x19, 0x1A, 0x1B,
            0x0D, 0x1D, 0x1E, 0x15,
        };

        /// <summary>
        /// Reverse GCR table: 5-bit code (0..31) → nibble, or <c>0xFF</c> for an invalid code
        /// (one that the encoder never produces). Built once from <see cref="NibbleToGcr"/> so
        /// it can never drift out of sync with the forward table.
        /// </summary>
        private static readonly byte[] GcrToNibble = BuildReverseTable();

        /// <summary>Number of 256-byte data bytes in one CBM sector.</summary>
        public const int SectorDataSize = 256;

        /// <summary>
        /// Encode four data bytes into five GCR bytes. Each input byte contributes its high
        /// nibble then its low nibble as two 5-bit codes; the 40 resulting bits are packed
        /// MSB-first into <paramref name="dest"/>[0..4]. This is the atomic GCR unit — the
        /// 1541 controller streams the disk in these 4→5 groups.
        /// </summary>
        /// <param name="src">Four source bytes (<c>src[0..3]</c>).</param>
        /// <param name="dest">Five-byte destination (<c>dest[0..4]</c>).</param>
        public static void Encode4Bytes(ReadOnlySpan<byte> src, Span<byte> dest)
        {
            // Accumulate the eight 5-bit codes (40 bits) into a 64-bit shifter, MSB-first,
            // then peel off five bytes. A wide accumulator keeps the bit-packing branch-free.
            ulong acc = 0;
            for (int i = 0; i < 4; i++)
            {
                acc = (acc << 5) | NibbleToGcr[(src[i] >> 4) & 0x0F];
                acc = (acc << 5) | NibbleToGcr[src[i] & 0x0F];
            }
            // 40 bits are now in the low 40 of acc, MSB of the first code at bit 39.
            dest[0] = (byte)(acc >> 32);
            dest[1] = (byte)(acc >> 24);
            dest[2] = (byte)(acc >> 16);
            dest[3] = (byte)(acc >> 8);
            dest[4] = (byte)acc;
        }

        /// <summary>
        /// Decode five GCR bytes back into the four data bytes they were encoded from. The
        /// inverse of <see cref="Encode4Bytes"/>: the 40 bits are split into eight 5-bit codes,
        /// each mapped back to a nibble, and the nibbles re-paired into bytes.
        /// </summary>
        /// <param name="src">Five GCR bytes (<c>src[0..4]</c>).</param>
        /// <param name="dest">Four-byte destination (<c>dest[0..3]</c>).</param>
        /// <returns><c>true</c> when every 5-bit group was a valid GCR code; <c>false</c> if any group was invalid.</returns>
        public static bool Decode4Bytes(ReadOnlySpan<byte> src, Span<byte> dest)
        {
            return Decode4BytesMarkingBad(src, dest) == 0;
        }

        /// <summary>
        /// Decode five GCR bytes into four data bytes like <see cref="Decode4Bytes"/>, and say
        /// WHICH of the four bytes held a 5-bit code the encoder never makes. The track decoder
        /// needs this: the last bytes of a block on a real disk are filler the drive never fully
        /// writes (see <see cref="GcrTrackDecoder"/>), so a bad code there must not fail the block.
        /// </summary>
        /// <param name="src">Five GCR bytes (<c>src[0..4]</c>).</param>
        /// <param name="dest">Four-byte destination (<c>dest[0..3]</c>).</param>
        /// <returns>A mask: bit <c>i</c> is set when <c>dest[i]</c> came from an invalid code. 0 = all four good.</returns>
        public static int Decode4BytesMarkingBad(ReadOnlySpan<byte> src, Span<byte> dest)
        {
            ulong acc = ((ulong)src[0] << 32) | ((ulong)src[1] << 24)
                      | ((ulong)src[2] << 16) | ((ulong)src[3] << 8) | src[4];
            int bad = 0;
            for (int i = 0; i < 4; i++)
            {
                // High nibble first (the earlier two 5-bit codes), then low.
                int hiCode = (int)((acc >> (35 - i * 10)) & 0x1F);
                int loCode = (int)((acc >> (30 - i * 10)) & 0x1F);
                byte hi = GcrToNibble[hiCode];
                byte lo = GcrToNibble[loCode];
                if (hi == 0xFF || lo == 0xFF)
                {
                    bad |= 1 << i;
                    hi &= 0x0F;
                    lo &= 0x0F;
                }
                dest[i] = (byte)((hi << 4) | lo);
            }
            return bad;
        }

        /// <summary>
        /// The header-block checksum carried in the GCR header for a sector.
        /// </summary>
        /// <param name="sector">Physical sector number.</param>
        /// <param name="track">Physical track number.</param>
        /// <param name="id1">Disk ID byte 1.</param>
        /// <param name="id2">Disk ID byte 2.</param>
        /// <returns><c>sector XOR track XOR id2 XOR id1</c>.</returns>
        public static byte HeaderChecksum(byte sector, byte track, byte id1, byte id2)
            => (byte)(sector ^ track ^ id2 ^ id1);

        /// <summary>
        /// The data-block checksum: the XOR of all 256 data bytes.
        /// </summary>
        /// <param name="data">The 256-byte sector payload.</param>
        /// <returns>The XOR of every byte.</returns>
        public static byte DataChecksum(ReadOnlySpan<byte> data)
        {
            byte chk = 0;
            for (int i = 0; i < SectorDataSize; i++)
            {
                chk ^= data[i];
            }
            return chk;
        }

        /// <summary>
        /// Convenience round-trip helper for tests/diagnostics: GCR-encode a 256-byte payload
        /// (as 64 four-byte groups → 320 GCR bytes) and decode it straight back. Returns the
        /// decoded 256 bytes, which — for valid GCR — equal the input. The sector data is a
        /// multiple of four bytes so it tiles exactly into 4→5 groups.
        /// </summary>
        /// <param name="data">The 256-byte payload.</param>
        /// <param name="gcr">Receives the 320 encoded GCR bytes.</param>
        public static void EncodeSectorData(ReadOnlySpan<byte> data, Span<byte> gcr)
        {
            // 256 / 4 = 64 groups, each 4 bytes → 5 GCR bytes = 320 bytes.
            Span<byte> grp = stackalloc byte[5];
            for (int g = 0; g < 64; g++)
            {
                Encode4Bytes(data.Slice(g * 4, 4), grp);
                for (int j = 0; j < 5; j++)
                {
                    gcr[g * 5 + j] = grp[j];
                }
            }
        }

        /// <summary>
        /// Inverse of <see cref="EncodeSectorData"/>: decode 320 GCR bytes back to 256 data bytes.
        /// </summary>
        /// <param name="gcr">The 320 encoded GCR bytes.</param>
        /// <param name="data">Receives the 256 decoded data bytes.</param>
        /// <returns><c>true</c> when every group decoded as valid GCR.</returns>
        public static bool DecodeSectorData(ReadOnlySpan<byte> gcr, Span<byte> data)
        {
            Span<byte> grp = stackalloc byte[4];
            bool ok = true;
            for (int g = 0; g < 64; g++)
            {
                if (!Decode4Bytes(gcr.Slice(g * 5, 5), grp))
                {
                    ok = false;
                }
                for (int j = 0; j < 4; j++)
                {
                    data[g * 4 + j] = grp[j];
                }
            }
            return ok;
        }

        // Build the reverse table from the forward one; every code the encoder never emits maps
        // to 0xFF (sentinel for "invalid GCR code").
        private static byte[] BuildReverseTable()
        {
            byte[] table = new byte[32];
            for (int i = 0; i < table.Length; i++)
            {
                table[i] = 0xFF;
            }
            for (byte nibble = 0; nibble < 16; nibble++)
            {
                table[NibbleToGcr[nibble]] = nibble;
            }
            return table;
        }
    }
}
