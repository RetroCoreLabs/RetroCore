//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Apple.FDD;
using NUnit.Framework;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// The Macintosh GCR codec checked against the format rules Apple states: the 6-and-2 code,
    /// the sector layout, the speed zones and the checksum.
    /// </summary>
    [TestFixture]
    public class MacGcrCodecTests
    {
        [Test]
        public void DiskBytes_Are64Distinct_TopBitSet_AtMostOnePairOfZeros_AndNeverAMark()
        {
            bool[] seen = new bool[256];
            for (int v = 0; v < 64; v++)
            {
                byte b = MacGcrCodec.Encode6(v);
                Assert.That(seen[b], Is.False, $"disk byte ${b:X2} used twice");
                seen[b] = true;
                Assert.That(b & 0x80, Is.Not.Zero, $"${b:X2} must have its top bit set");
                string bits = Convert.ToString(b, 2).PadLeft(8, '0');
                Assert.That(bits, Does.Not.Contain("000"), $"${b:X2} has three zeros in a row");
                Assert.That(CountPairs(bits), Is.LessThanOrEqualTo(1), $"${b:X2} has more than one pair of zeros");
                Assert.That(b, Is.Not.EqualTo(0xD5).And.Not.EqualTo(0xAA), "the mark bytes carry no data");
                Assert.That(MacGcrCodec.Decode6(b), Is.EqualTo(v), "decode must undo encode");
                if (v > 0) Assert.That(b, Is.GreaterThan(MacGcrCodec.Encode6(v - 1)), "the table is ascending");
            }
        }

        [Test]
        public void Decode6_RejectsMarksSyncAndBytesWithoutAValue()
        {
            Assert.Multiple(() =>
            {
                Assert.That(MacGcrCodec.Decode6(0xD5), Is.EqualTo(-1));
                Assert.That(MacGcrCodec.Decode6(0xAA), Is.EqualTo(-1));
                Assert.That(MacGcrCodec.Decode6(0x00), Is.EqualTo(-1));
                Assert.That(MacGcrCodec.Decode6(0x7F), Is.EqualTo(-1), "top bit clear");
                Assert.That(MacGcrCodec.Decode6(0x95), Is.EqualTo(-1), "a value Apple's table leaves out");
                Assert.That(MacGcrCodec.Decode6(0xFF), Is.EqualTo(63), "the sync byte pattern is also the value 63 inside a field");
            });
        }

        [Test]
        public void SectorsPerTrack_FollowsTheFiveSpeedZones_AndSumsTo1600OnAnEightHundredKDisk()
        {
            Assert.Multiple(() =>
            {
                Assert.That(MacGcrCodec.SectorsPerTrack(0), Is.EqualTo(12));
                Assert.That(MacGcrCodec.SectorsPerTrack(15), Is.EqualTo(12));
                Assert.That(MacGcrCodec.SectorsPerTrack(16), Is.EqualTo(11));
                Assert.That(MacGcrCodec.SectorsPerTrack(31), Is.EqualTo(11));
                Assert.That(MacGcrCodec.SectorsPerTrack(32), Is.EqualTo(10));
                Assert.That(MacGcrCodec.SectorsPerTrack(47), Is.EqualTo(10));
                Assert.That(MacGcrCodec.SectorsPerTrack(48), Is.EqualTo(9));
                Assert.That(MacGcrCodec.SectorsPerTrack(63), Is.EqualTo(9));
                Assert.That(MacGcrCodec.SectorsPerTrack(64), Is.EqualTo(8));
                Assert.That(MacGcrCodec.SectorsPerTrack(79), Is.EqualTo(8));
            });
            int total = 0;
            for (int t = 0; t < 80; t++) total += MacGcrCodec.SectorsPerTrack(t) * 2;
            Assert.That(total * 512, Is.EqualTo(819200), "two sides of 80 tracks hold exactly 800K");
            Assert.That(MacGcrCodec.SectorsBefore(79, 1, 2) + MacGcrCodec.SectorsPerTrack(79), Is.EqualTo(1600));
            Assert.That(MacGcrCodec.SectorsBefore(0, 1, 2), Is.EqualTo(12), "side 1 of track 0 follows side 0's twelve sectors");
            Assert.That(MacGcrCodec.SectorsBefore(1, 0, 1), Is.EqualTo(12), "a one-sided image has one side per track");
        }

        [Test]
        public void AddressField_RoundTrips_IncludingTracksAbove63_AndCatchesACorruptNibble()
        {
            Span<byte> field = stackalloc byte[5];
            MacGcrCodec.EncodeAddressField(79, 7, 1, MacGcrCodec.FormatTwoSided, field);
            Assert.That(MacGcrCodec.DecodeAddressField(field, out int track, out int sector, out int side, out byte format), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(track, Is.EqualTo(79));
                Assert.That(sector, Is.EqualTo(7));
                Assert.That(side, Is.EqualTo(1));
                Assert.That(format, Is.EqualTo(MacGcrCodec.FormatTwoSided));
            });

            MacGcrCodec.EncodeAddressField(5, 0, 0, MacGcrCodec.FormatOneSided, field);
            Assert.That(MacGcrCodec.DecodeAddressField(field, out track, out sector, out side, out format), Is.True);
            Assert.That((track, sector, side), Is.EqualTo((5, 0, 0)));

            field[1] = MacGcrCodec.Encode6(sector + 1); // sector nibble changed, checksum not
            Assert.That(MacGcrCodec.DecodeAddressField(field, out _, out _, out _, out _), Is.False, "the checksum nibble must catch a changed nibble");
        }

        [Test]
        public void DataField_RoundTripsTagsAndData_And703BytesLong()
        {
            byte[] tags = new byte[MacGcrCodec.TagBytes];
            byte[] data = new byte[MacGcrCodec.SectorBytes];
            Random rng = new Random(1234);
            rng.NextBytes(tags);
            rng.NextBytes(data);

            byte[] field = new byte[MacGcrCodec.DataFieldNibbles];
            MacGcrCodec.EncodeDataField(tags, data, field);
            for (int i = 0; i < field.Length; i++)
                Assert.That(MacGcrCodec.Decode6(field[i]), Is.GreaterThanOrEqualTo(0), $"every byte on disk carries a value (index {i})");

            byte[] tagsBack = new byte[MacGcrCodec.TagBytes];
            byte[] dataBack = new byte[MacGcrCodec.SectorBytes];
            Assert.That(MacGcrCodec.DecodeDataField(field, tagsBack, dataBack), Is.True, "checksum must match");
            Assert.That(tagsBack, Is.EqualTo(tags));
            Assert.That(dataBack, Is.EqualTo(data));
        }

        [Test]
        public void DataField_AllZeroSector_RoundTrips_AndChecksumIsZero()
        {
            byte[] tags = new byte[MacGcrCodec.TagBytes];
            byte[] data = new byte[MacGcrCodec.SectorBytes];
            byte[] field = new byte[MacGcrCodec.DataFieldNibbles];
            MacGcrCodec.EncodeDataField(tags, data, field);
            // With all-zero input every sum stays zero, so the last four nibbles encode zero.
            for (int i = MacGcrCodec.PayloadNibbles; i < MacGcrCodec.DataFieldNibbles; i++)
                Assert.That(MacGcrCodec.Decode6(field[i]), Is.EqualTo(0));
            byte[] tagsBack = new byte[MacGcrCodec.TagBytes];
            byte[] dataBack = new byte[MacGcrCodec.SectorBytes];
            Assert.That(MacGcrCodec.DecodeDataField(field, tagsBack, dataBack), Is.True);
            Assert.That(dataBack, Is.EqualTo(data));
        }

        [Test]
        public void DataField_AChangedPayloadByte_FailsTheChecksum()
        {
            byte[] tags = new byte[MacGcrCodec.TagBytes];
            byte[] data = new byte[MacGcrCodec.SectorBytes];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 3 + 1);
            byte[] field = new byte[MacGcrCodec.DataFieldNibbles];
            MacGcrCodec.EncodeDataField(tags, data, field);

            // Swap one data nibble for a different valid disk byte.
            int v = MacGcrCodec.Decode6(field[100]);
            field[100] = MacGcrCodec.Encode6((v + 1) & 0x3F);

            byte[] tagsBack = new byte[MacGcrCodec.TagBytes];
            byte[] dataBack = new byte[MacGcrCodec.SectorBytes];
            Assert.That(MacGcrCodec.DecodeDataField(field, tagsBack, dataBack), Is.False);
        }

        [Test]
        public void BuildTrack_LaysOutEverySector_WithSyncMarksHeaderDataAndBitSlipBytes()
        {
            const int track = 20; // zone 1: 11 sectors
            int sectors = MacGcrCodec.SectorsPerTrack(track);
            byte[] tags = new byte[sectors * MacGcrCodec.TagBytes];
            byte[] data = new byte[sectors * MacGcrCodec.SectorBytes];
            for (int s = 0; s < sectors; s++) data[s * MacGcrCodec.SectorBytes] = (byte)(0x40 + s);

            byte[] trackBytes = new byte[MacGcrCodec.MaxTrackBytes()];
            int written = MacGcrCodec.BuildTrack(track, 1, MacGcrCodec.FormatTwoSided, tags, data, trackBytes);
            Assert.That(written, Is.EqualTo(MacGcrCodec.TrackBytes(sectors)));

            int pos = 0;
            byte[] tagsBack = new byte[MacGcrCodec.TagBytes];
            byte[] dataBack = new byte[MacGcrCodec.SectorBytes];
            for (int place = 0; place < sectors; place++)
            {
                int s = MacGcrCodec.SectorAt(place, sectors);
                for (int i = 0; i < MacGcrCodec.SyncBytesBeforeMark; i++) Assert.That(trackBytes[pos++], Is.EqualTo(0xFF), "self-sync before the address mark");
                Assert.That((trackBytes[pos], trackBytes[pos + 1], trackBytes[pos + 2]), Is.EqualTo(((byte)0xD5, (byte)0xAA, (byte)0x96)), "address mark");
                pos += 3;
                Assert.That(MacGcrCodec.DecodeAddressField(trackBytes.AsSpan(pos, 5), out int t, out int sec, out int side, out byte fmt), Is.True);
                Assert.That((t, sec, side, fmt), Is.EqualTo((track, s, 1, MacGcrCodec.FormatTwoSided)));
                pos += 5;
                Assert.That((trackBytes[pos], trackBytes[pos + 1]), Is.EqualTo(((byte)0xDE, (byte)0xAA)), "bit-slip bytes after the address field");
                pos += 2 + MacGcrCodec.GapAfterAddress;
                for (int i = 0; i < MacGcrCodec.SyncBytesBeforeMark; i++) Assert.That(trackBytes[pos++], Is.EqualTo(0xFF), "self-sync before the data mark");
                Assert.That((trackBytes[pos], trackBytes[pos + 1], trackBytes[pos + 2]), Is.EqualTo(((byte)0xD5, (byte)0xAA, (byte)0xAD)), "data mark");
                pos += 3;
                Assert.That(MacGcrCodec.Decode6(trackBytes[pos++]), Is.EqualTo(s), "sector nibble");
                Assert.That(MacGcrCodec.DecodeDataField(trackBytes.AsSpan(pos, MacGcrCodec.DataFieldNibbles), tagsBack, dataBack), Is.True);
                Assert.That(dataBack[0], Is.EqualTo((byte)(0x40 + s)), "the sector's own data came back");
                pos += MacGcrCodec.DataFieldNibbles;
                Assert.That((trackBytes[pos], trackBytes[pos + 1]), Is.EqualTo(((byte)0xDE, (byte)0xAA)), "bit-slip bytes after the data field");
                pos += 2 + MacGcrCodec.GapAfterData;
            }
            Assert.That(pos, Is.EqualTo(written));
            Assert.That(MacGcrCodec.TrackBytes(1), Is.EqualTo(794), "one sector slot is 794 bytes, so a zone's track time matches the drive's rotation");
        }

        /// <summary>
        /// The order in which the ROMs of the Macintosh Plus, SE and IIci write the sectors when they format a disk
        /// (measured from their Disk Driver's format call, all 80 tracks and both sides).
        /// </summary>
        /// <param name="track">A track of the speed zone.</param>
        /// <param name="order">The sector numbers as they come under the head.</param>
        [TestCase(0, "0 6 1 7 2 8 3 9 4 10 5 11")]
        [TestCase(16, "0 6 1 7 2 8 3 9 4 10 5")]
        [TestCase(32, "0 5 1 6 2 7 3 8 4 9")]
        [TestCase(48, "0 5 1 6 2 7 3 8 4")]
        [TestCase(64, "0 4 1 5 2 6 3 7")]
        public void BuildTrack_HasTheSectorsInTheOrderTheRomFormats(int track, string order)
        {
            int sectors = MacGcrCodec.SectorsPerTrack(track);
            byte[] trackBytes = new byte[MacGcrCodec.TrackBytes(sectors)];
            MacGcrCodec.BuildTrack(track, 0, MacGcrCodec.FormatTwoSided, new byte[sectors * MacGcrCodec.TagBytes], new byte[sectors * MacGcrCodec.SectorBytes], trackBytes);

            int[] found = new int[sectors];
            for (int place = 0; place < sectors; place++)
            {
                int address = MacGcrCodec.TrackBytes(place) + MacGcrCodec.SyncBytesBeforeMark + 3;
                Assert.That(MacGcrCodec.DecodeAddressField(trackBytes.AsSpan(address, 5), out _, out found[place], out _, out _), Is.True);
            }
            Assert.That(string.Join(" ", found), Is.EqualTo(order));
        }

        private static int CountPairs(string bits)
        {
            int pairs = 0;
            for (int i = 0; i + 1 < bits.Length; i++)
            {
                if (bits[i] == '0' && bits[i + 1] == '0') { pairs++; i++; }
            }
            return pairs;
        }

        [Test]
        public void BuildTrack_SyncMask_MarksEverySyncAndGapByte_AndNothingElse()
        {
            // Track 0, two sides' format: 12 sectors; per sector 6 + 10 + 6 + 53 self-sync/gap
            // bytes, and every other byte (marks, fields, bit-slip bytes) is data. Data bytes can
            // be $FF too, so the mask is the only honest way to tell a sync field.
            int sectors = MacGcrCodec.SectorsPerTrack(0);
            byte[] tags = new byte[sectors * MacGcrCodec.TagBytes];
            byte[] data = new byte[sectors * MacGcrCodec.SectorBytes];
            for (int i = 0; i < data.Length; i++) data[i] = 0xFF; // encodes to runs of $FF nibbles
            byte[] track = new byte[MacGcrCodec.MaxTrackBytes()];
            bool[] sync = new bool[track.Length];
            int length = MacGcrCodec.BuildTrack(0, 0, MacGcrCodec.FormatTwoSided, tags, data, track, sync);

            int syncCount = 0;
            int ffDataCount = 0;
            for (int i = 0; i < length; i++)
            {
                if (sync[i]) { syncCount++; Assert.That(track[i], Is.EqualTo(MacGcrCodec.SyncByte), $"byte {i} flagged sync must be $FF"); }
                else if (track[i] == MacGcrCodec.SyncByte) ffDataCount++;
            }
            int perSector = MacGcrCodec.SyncBytesBeforeMark + MacGcrCodec.GapAfterAddress + MacGcrCodec.SyncBytesBeforeMark + MacGcrCodec.GapAfterData;
            Assert.That(syncCount, Is.EqualTo(sectors * perSector), "every self-sync and gap byte is flagged");
            Assert.That(ffDataCount, Is.GreaterThan(0), "an all-$FF sector produces data $FF nibbles that are NOT flagged");
        }
    }
}
