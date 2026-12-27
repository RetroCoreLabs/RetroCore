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
    /// Turns the raw bits of one GCR track back into 256-byte sectors: the way from what the
    /// drive's write head put on a track to the bytes of a <c>.d64</c> / <c>.d71</c> image.
    /// </summary>
    /// <remarks>
    /// <para>The track is searched bit by bit, at any bit position, because the drive ROM writes
    /// a data block where the head happens to be after the header, not on a byte border of our
    /// array. A block starts after a sync mark (ten or more 1-bits in a row). The first decoded
    /// byte says what it is: <c>$08</c> a header block (checksum, sector, track, id2, id1),
    /// <c>$07</c> a data block (256 bytes and their XOR checksum). A data block belongs to the
    /// header block that was seen last before it. This is the layout <see cref="GcrDisk.BuildTrack(int, int, ReadOnlySpan{byte}, byte, byte)"/>
    /// makes and the one the drive ROM writes (1541-II write routine $F586-$F5D6, format routine).</para>
    ///
    /// <para><b>What is checked</b> before a sector counts as good: every 5-bit code of the
    /// header's first six bytes and of the data block's first 258 bytes is a real GCR code, both
    /// checksums fit, the header names the track that was asked for, and the sector number is
    /// on the track. <b>What is not checked</b>: the two filler bytes that end each block. The
    /// drive switches the head back to reading while the last GCR byte is still going out (ROM
    /// $F5CA-$F5D1: one more byte-ready, then read mode), so on a rewritten sector that byte
    /// holds leftovers of what was there before. The disk ID in the header is not checked
    /// either: the image has only one ID (in the BAM sector) and no place to keep the ID of
    /// each header.</para>
    /// </remarks>
    public static class GcrTrackDecoder
    {
        /// <summary>First decoded byte of a header block.</summary>
        public const byte HeaderBlockId = 0x08;

        /// <summary>First decoded byte of a data block.</summary>
        public const byte DataBlockId = 0x07;

        /// <summary>The number of 1-bits in a row that make a sync mark for the read circuit.</summary>
        private const int SyncBitRun = 10;

        /// <summary>GCR bytes of a header block (two groups of five).</summary>
        private const int HeaderGcrBytes = 10;

        /// <summary>GCR bytes of a data block (65 groups of five).</summary>
        private const int DataGcrBytes = 325;

        /// <summary>
        /// Decodes every sector found on a track.
        /// </summary>
        /// <param name="track">The track to read. Its head is not moved.</param>
        /// <param name="headerTrackNumber">
        /// The track number the headers must carry: the image's track number (36-70 on the second
        /// side of a 1571 disk), not the head position.
        /// </param>
        /// <param name="sectorCount">Number of sectors the image has on this track.</param>
        /// <param name="sectorData">
        /// Receives the sectors: <c>sectorData[s*256 .. s*256+255]</c> is sector <c>s</c>. Only
        /// the sectors marked good are filled in. At least <c>sectorCount*256</c> bytes.
        /// </param>
        /// <param name="good">
        /// Receives, per sector, whether a header and a data block were found and passed every
        /// check. At least <paramref name="sectorCount"/> entries.
        /// </param>
        /// <returns>The number of good sectors.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="track"/> is null.</exception>
        /// <exception cref="ArgumentException">A destination is too short.</exception>
        public static int DecodeSectors(GcrTrack track, int headerTrackNumber, int sectorCount, Span<byte> sectorData, Span<bool> good)
        {
            if (track == null)
            {
                throw new ArgumentNullException(nameof(track));
            }
            if (sectorData.Length < sectorCount * GcrCodec.SectorDataSize)
            {
                throw new ArgumentException("sectorData must hold sectorCount * 256 bytes", nameof(sectorData));
            }
            if (good.Length < sectorCount)
            {
                throw new ArgumentException("good must hold sectorCount entries", nameof(good));
            }

            for (int s = 0; s < sectorCount; s++)
            {
                good[s] = false;
            }

            int bitLength = track.BitLength;
            Span<byte> gcr = stackalloc byte[DataGcrBytes];
            Span<byte> block = stackalloc byte[260];

            // The track is a ring. The search starts at bit 0 and goes round once to find the
            // first block start, then once more from there, so a data block whose header lies
            // before bit 0 is met again at the end with its header known.
            int run = 0;
            int firstStart = -1;
            int pendingSector = -1;
            int goodCount = 0;
            int limit = bitLength * 2 + SyncBitRun;
            for (int i = 0; i < limit; i++)
            {
                if (track.GetBit(i) != 0)
                {
                    run++;
                    continue;
                }

                bool afterSync = run >= SyncBitRun;
                run = 0;
                if (!afterSync)
                {
                    continue;
                }

                // Bit i is the first bit after a sync mark: the first bit of a block.
                if (firstStart < 0)
                {
                    firstStart = i;
                }
                else if (i > firstStart + bitLength)
                {
                    break;
                }

                ReadGcrBytes(track, i, gcr.Slice(0, 5));
                GcrCodec.Decode4BytesMarkingBad(gcr.Slice(0, 5), block.Slice(0, 4));
                if (block[0] == HeaderBlockId)
                {
                    pendingSector = DecodeHeader(track, i, gcr, block, headerTrackNumber, sectorCount);
                }
                else if (block[0] == DataBlockId)
                {
                    if (pendingSector >= 0 && DecodeData(track, i, gcr, block))
                    {
                        if (!good[pendingSector])
                        {
                            goodCount++;
                        }
                        good[pendingSector] = true;
                        block.Slice(1, GcrCodec.SectorDataSize).CopyTo(sectorData.Slice(pendingSector * GcrCodec.SectorDataSize));
                    }
                    pendingSector = -1;
                }
            }

            return goodCount;
        }

        // Decodes the header block that starts at a bit position. Returns its sector number, or
        // -1 when a check fails (bad code, bad checksum, other track, sector not on the track).
        private static int DecodeHeader(GcrTrack track, int startBit, Span<byte> gcr, Span<byte> block, int headerTrackNumber, int sectorCount)
        {
            ReadGcrBytes(track, startBit, gcr.Slice(0, HeaderGcrBytes));
            int bad = GcrCodec.Decode4BytesMarkingBad(gcr.Slice(0, 5), block.Slice(0, 4));
            // Second group: id2, id1, then two filler bytes that are not checked.
            bad |= GcrCodec.Decode4BytesMarkingBad(gcr.Slice(5, 5), block.Slice(4, 4)) & 0x03;
            if (bad != 0)
            {
                return -1;
            }

            byte checksum = block[1];
            byte sector = block[2];
            byte trk = block[3];
            byte id2 = block[4];
            byte id1 = block[5];
            if (checksum != GcrCodec.HeaderChecksum(sector, trk, id1, id2))
            {
                return -1;
            }
            if (trk != headerTrackNumber || sector >= sectorCount)
            {
                return -1;
            }
            return sector;
        }

        // Decodes the data block that starts at a bit position into block[0..259]
        // ($07, 256 data bytes, checksum, two filler bytes). True when codes and checksum fit.
        private static bool DecodeData(GcrTrack track, int startBit, Span<byte> gcr, Span<byte> block)
        {
            ReadGcrBytes(track, startBit, gcr);
            int bad = 0;
            for (int g = 0; g < 64; g++)
            {
                bad |= GcrCodec.Decode4BytesMarkingBad(gcr.Slice(g * 5, 5), block.Slice(g * 4, 4));
            }
            // Last group: data byte 255, the checksum, then the two filler bytes (not checked).
            bad |= GcrCodec.Decode4BytesMarkingBad(gcr.Slice(320, 5), block.Slice(256, 4)) & 0x03;
            if (bad != 0)
            {
                return false;
            }
            return block[257] == GcrCodec.DataChecksum(block.Slice(1, GcrCodec.SectorDataSize));
        }

        // Copies GCR bytes off the track from any bit position (most significant bit first).
        private static void ReadGcrBytes(GcrTrack track, int startBit, Span<byte> dest)
        {
            int bit = startBit;
            for (int i = 0; i < dest.Length; i++)
            {
                int value = 0;
                for (int b = 0; b < 8; b++)
                {
                    value = (value << 1) | track.GetBit(bit++);
                }
                dest[i] = (byte)value;
            }
        }
    }
}
