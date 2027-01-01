//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using RetroCore.Chips.Atari.Storage.Stx;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Storage
{
    /// <summary>
    /// Tests for the PASTI (<c>.stx</c>) image parser — the file/track/sector decode,
    /// the "simple" vs full-descriptor track layouts, fuzzy + record-not-found sectors,
    /// and rejection of malformed input. The full-image cases are built byte-by-byte in
    /// the test (clean-room vectors); a real Dungeon Master dump is also parsed when
    /// present on the host.
    /// </summary>
    [TestFixture]
    public class StxDiskImageTests
    {
        // ── Header / magic ─────────────────────────────────────────────────

        [Test]
        public void Parse_RejectsNonStxMagic()
        {
            byte[] notStx = new byte[32];
            notStx[0] = (byte)'N'; notStx[1] = (byte)'O';
            Assert.That(() => StxDiskImage.Parse(notStx), Throws.ArgumentException);
            Assert.That(StxDiskImage.LooksLikeStx(notStx), Is.False);
        }

        [Test]
        public void Parse_RejectsTooShort()
        {
            Assert.That(() => StxDiskImage.Parse(new byte[8]), Throws.ArgumentException);
        }

        [Test]
        public void Parse_HeaderFields_AreDecoded()
        {
            byte[] img = BuildImage(version: 3, imagingTool: 0xCC, revision: 0x02, tracks: Array.Empty<byte[]>());
            StxDiskImage stx = StxDiskImage.Parse(img);
            Assert.That(stx.Version, Is.EqualTo((ushort)3));
            Assert.That(stx.ImagingTool, Is.EqualTo((ushort)0xCC));
            Assert.That(stx.Revision, Is.EqualTo((byte)0x02));
            Assert.That(stx.TrackCount, Is.EqualTo(0));
        }

        // ── "Simple" track (no sector descriptor blocks) ───────────────────

        [Test]
        public void SimpleTrack_SynthesisesSequentialSectorIds()
        {
            // A track of 9 × 512-byte sectors with NO sector-block flag: the address fields
            // are synthesised (sector = index+1, size 512, track/side from the header).
            byte[] track = BuildSimpleTrack(trackNumber: 3, side: 1, sectorCount: 9, fillBase: 0x10);
            byte[] img = BuildImage(version: 3, imagingTool: 1, revision: 0, tracks: new[] { track });

            StxDiskImage stx = StxDiskImage.Parse(img);
            Assert.That(stx.TrackCount, Is.EqualTo(1));

            StxTrack t = stx[0];
            Assert.That(t.TrackNumber, Is.EqualTo(3));
            Assert.That(t.Side, Is.EqualTo(1));
            Assert.That(t.SectorCount, Is.EqualTo(9));
            Assert.That(t.HasTrackImage, Is.False);

            for (int s = 0; s < 9; s++)
            {
                StxSector sec = t[s];
                Assert.That(sec.IdTrack, Is.EqualTo((byte)3));
                Assert.That(sec.IdHead, Is.EqualTo((byte)1));
                Assert.That(sec.IdSector, Is.EqualTo((byte)(s + 1)));
                Assert.That(sec.SectorSize, Is.EqualTo(512));
                Assert.That(sec.IsRecordNotFound, Is.False);
                Assert.That(sec.HasFuzzyBits, Is.False);
                // First data byte was filled with fillBase + sector index.
                Assert.That(sec.Data[0], Is.EqualTo((byte)(0x10 + s)));
            }

            // FindTrack maps the physical (track, side).
            Assert.That(stx.FindTrack(3, 1), Is.SameAs(t));
            Assert.That(stx.FindTrack(3, 0), Is.Null);
        }

        // ── Full-descriptor track (fuzzy + RNF) ────────────────────────────

        [Test]
        public void FullTrack_ParsesDescriptors_FuzzyAndRecordNotFound()
        {
            // Three sectors: a normal one, a fuzzy one (weak bits), and a record-not-found
            // one (address field, no data) — the building blocks of STX copy protection.
            byte[] track = BuildFullTrack(trackNumber: 0, side: 0);
            byte[] img = BuildImage(version: 3, imagingTool: 0xCC, revision: 0, tracks: new[] { track });

            StxDiskImage stx = StxDiskImage.Parse(img);
            StxTrack t = stx[0];
            Assert.That(t.SectorCount, Is.EqualTo(3));

            // Sector 0 — normal.
            StxSector s0 = t[0];
            Assert.That(s0.IdSector, Is.EqualTo((byte)1));
            Assert.That(s0.SectorSize, Is.EqualTo(512));
            Assert.That(s0.IsRecordNotFound, Is.False);
            Assert.That(s0.HasFuzzyBits, Is.False);
            Assert.That(s0.Data[0], Is.EqualTo((byte)0xA0));
            Assert.That(s0.IdCrc, Is.EqualTo((ushort)0x1234), "ID_CRC is decoded big-endian");

            // Sector 1 — fuzzy / weak bits.
            StxSector s1 = t[1];
            Assert.That(s1.IdSector, Is.EqualTo((byte)2));
            Assert.That(s1.HasFuzzyBits, Is.True);
            Assert.That(s1.FuzzyMask.Length, Is.EqualTo(512));
            Assert.That(s1.Data[0], Is.EqualTo((byte)0xB0));
            Assert.That(s1.FuzzyMask[0], Is.EqualTo((byte)0xFF));

            // Sector 2 — record not found (no data).
            StxSector s2 = t[2];
            Assert.That(s2.IdSector, Is.EqualTo((byte)3));
            Assert.That(s2.IsRecordNotFound, Is.True);
            Assert.That(s2.Data.Length, Is.EqualTo(0));

            Assert.That(t.FindSectorById(2), Is.SameAs(s1));
            Assert.That(t.FindSectorById(9), Is.Null);
        }

        [Test]
        public void Parse_TruncatedTrackBlock_Throws()
        {
            byte[] track = BuildSimpleTrack(trackNumber: 0, side: 0, sectorCount: 9, fillBase: 0);
            byte[] img = BuildImage(version: 3, imagingTool: 1, revision: 0, tracks: new[] { track });
            // Chop the last 100 bytes so the declared block runs past EOF.
            byte[] truncated = new byte[img.Length - 100];
            Array.Copy(img, truncated, truncated.Length);
            Assert.That(() => StxDiskImage.Parse(truncated), Throws.InstanceOf<InvalidDataException>());
        }

        // ── Real Dungeon Master dump (when present on the host) ────────────

        [Test]
        public void RealDungeonMaster_ParsesHeaderAndAllTracks()
        {
            string path = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "AtariST", "Media", "Disks", "Dungeon Master.stx");
            if (!File.Exists(path)) Assert.Ignore($"Dungeon Master.stx not present at {path}");

            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(StxDiskImage.LooksLikeStx(bytes), Is.True);

            StxDiskImage stx = StxDiskImage.Parse(bytes);
            Assert.That(stx.Version, Is.EqualTo((ushort)3));
            // Discovery Cartridge dumps stamp 0xCC across the header's tool/reserved bytes.
            Assert.That(stx.ImagingTool, Is.EqualTo((ushort)0xCCCC), "Discovery Cartridge dump");
            Assert.That(stx.TrackCount, Is.EqualTo(80));

            // Every track must have parsed; count the protection-relevant features so the
            // parser is exercised end-to-end on a real, heavily-protected image.
            int totalSectors = 0, fuzzy = 0, rnf = 0, variable = 0, withImage = 0;
            for (int i = 0; i < stx.TrackCount; i++)
            {
                StxTrack t = stx[i];
                if (t.HasTrackImage) withImage++;
                for (int s = 0; s < t.SectorCount; s++)
                {
                    totalSectors++;
                    StxSector sec = t[s];
                    if (sec.HasFuzzyBits) fuzzy++;
                    if (sec.IsRecordNotFound) rnf++;
                    if (sec.HasVariableTime) variable++;
                }
            }

            TestContext.Out.WriteLine(
                $"Dungeon Master.stx: {stx.TrackCount} tracks, {totalSectors} sectors, " +
                $"{fuzzy} fuzzy, {rnf} RNF, {variable} variable-time, {withImage} with track image");
            Assert.That(totalSectors, Is.GreaterThan(0), "the real image must yield sectors");
        }

        // ── Synthetic .stx builders (clean-room test vectors) ──────────────

        /// <summary>
        /// Assemble a complete <c>.stx</c> image: 16-byte header + the supplied track blocks.
        /// </summary>
        private static byte[] BuildImage(ushort version, ushort imagingTool, byte revision, byte[][] tracks)
        {
            int total = 16;
            for (int i = 0; i < tracks.Length; i++) total += tracks[i].Length;

            byte[] img = new byte[total];
            img[0] = (byte)'R'; img[1] = (byte)'S'; img[2] = (byte)'Y'; img[3] = 0x00;
            BinaryPrimitives.WriteUInt16LittleEndian(img.AsSpan(4), version);
            BinaryPrimitives.WriteUInt16LittleEndian(img.AsSpan(6), imagingTool);
            img[10] = (byte)tracks.Length;
            img[11] = revision;

            int pos = 16;
            for (int i = 0; i < tracks.Length; i++)
            {
                Array.Copy(tracks[i], 0, img, pos, tracks[i].Length);
                pos += tracks[i].Length;
            }
            return img;
        }

        /// <summary>
        /// Build a "simple" track block: 16-byte header (no SECTOR_BLOCK flag) followed by
        /// <paramref name="sectorCount"/> × 512 data bytes. Sector <c>s</c>'s first data
        /// byte is <c>fillBase + s</c> so the test can prove the right data landed.
        /// </summary>
        private static byte[] BuildSimpleTrack(int trackNumber, int side, int sectorCount, int fillBase)
        {
            int blockSize = 16 + sectorCount * 512;
            byte[] block = new byte[blockSize];
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0), (uint)blockSize);     // BlockSize
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 0);                    // FuzzySize
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), (ushort)sectorCount);  // SectorsCount
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(10), 0);                   // Flags (no SECTOR_BLOCK)
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(12), 6250);                // MFMSize
            block[14] = (byte)((trackNumber & 0x7F) | ((side & 1) << 7));                    // TrackNumber|Side
            block[15] = 0xCC;                                                                // RecordType

            for (int s = 0; s < sectorCount; s++)
                block[16 + s * 512] = (byte)(fillBase + s);
            return block;
        }

        /// <summary>
        /// Build a full-descriptor track block with three sectors: normal, fuzzy, and
        /// record-not-found. Layout: header | 3 descriptors | fuzzy bytes | sector data.
        /// </summary>
        private static byte[] BuildFullTrack(int trackNumber, int side)
        {
            const int sectorCount = 3;
            const int secSize = 512;
            const int fuzzySize = secSize;          // one fuzzy sector → one 512-byte mask
            // Data region holds sector 0 and sector 1 (sector 2 is RNF → no data).
            int dataRegion = 2 * secSize;

            int descBase = 16;
            int fuzzyBase = descBase + sectorCount * 16;
            int dataBase = fuzzyBase + fuzzySize;
            int blockSize = dataBase + dataRegion;

            byte[] block = new byte[blockSize];
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0), (uint)blockSize);     // BlockSize
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), (uint)fuzzySize);     // FuzzySize
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), sectorCount);          // SectorsCount
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(10), 0x0001);             // Flags = SECTOR_BLOCK
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(12), 6250);                // MFMSize
            block[14] = (byte)((trackNumber & 0x7F) | ((side & 1) << 7));
            block[15] = 0xCC;

            // Descriptor 0 — normal sector 1, data offset 0, CRC 0x1234, no flags.
            WriteSectorDescriptor(block, descBase + 0 * 16, dataOffset: 0, idSector: 1,
                idSize: 2, idCrc: 0x1234, fdcStatus: 0);
            // Descriptor 1 — fuzzy sector 2, data offset 512, FUZZY flag (bit 7).
            WriteSectorDescriptor(block, descBase + 1 * 16, dataOffset: (uint)secSize, idSector: 2,
                idSize: 2, idCrc: 0x5678, fdcStatus: StxSector.FlagFuzzy);
            // Descriptor 2 — record-not-found sector 3, RNF flag (bit 4), no data.
            WriteSectorDescriptor(block, descBase + 2 * 16, dataOffset: 0, idSector: 3,
                idSize: 2, idCrc: 0x9ABC, fdcStatus: StxSector.FlagRnf);

            // Fuzzy mask for sector 1 (all weak).
            for (int i = 0; i < fuzzySize; i++) block[fuzzyBase + i] = 0xFF;

            // Sector data: sector 0 starts 0xA0, sector 1 starts 0xB0.
            block[dataBase + 0] = 0xA0;
            block[dataBase + secSize] = 0xB0;
            return block;
        }

        /// <summary>Write one 16-byte sector descriptor into <paramref name="block"/> at <paramref name="at"/>.</summary>
        private static void WriteSectorDescriptor(byte[] block, int at, uint dataOffset, byte idSector,
            byte idSize, ushort idCrc, byte fdcStatus)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(at), dataOffset);   // DataOffset
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at + 4), 0);        // BitPosition
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(at + 6), 0);        // ReadTime
            block[at + 8] = 0;            // ID_Track
            block[at + 9] = 0;            // ID_Head
            block[at + 10] = idSector;    // ID_Sector
            block[at + 11] = idSize;      // ID_Size
            block[at + 12] = (byte)(idCrc >> 8);   // ID_CRC big-endian
            block[at + 13] = (byte)(idCrc & 0xFF);
            block[at + 14] = fdcStatus;   // FDC_Status
            block[at + 15] = 0;           // Reserved
        }

        // ── Variable-bit-width timing tables (revision 2) ───────────────────

        [Test]
        public void VariableTimeSector_TimingTable_IsParsed()
        {
            // One 512-byte sector flagged variable-time, with a timing region after the
            // sector data: 4-byte header (flags + size) then (512/16)*2 = 64 timing bytes.
            const int secSize = 512;
            const int timingLen = (secSize / 16) * 2;     // 64
            int descBase = 16;
            int dataBase = descBase + 16;                 // 1 descriptor, no fuzzy
            int timingHdr = dataBase + secSize;           // timing region starts after the data
            int blockSize = timingHdr + 4 + timingLen;

            byte[] track = new byte[blockSize];
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(0), (uint)blockSize);
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(4), 0);          // FuzzySize
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(8), 1);          // 1 sector
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(10), 0x0001);    // SECTOR_BLOCK
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(12), 6250);
            track[14] = 0x00; track[15] = 0xCC;
            // Descriptor: sector 1, size 512, VARIABLE_TIME flag (bit 0).
            WriteSectorDescriptor(track, descBase, dataOffset: 0, idSector: 1, idSize: 2,
                idCrc: 0, fdcStatus: StxSector.FlagVariableTime);
            // Timing header (flags=5, size) then a recognisable table: block 1 = 0x0085 ...
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(timingHdr), 5);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(timingHdr + 2), (ushort)(4 + timingLen));   // with this header
            track[timingHdr + 4 + 0] = 0x00; track[timingHdr + 4 + 1] = 0x85;   // first block timing

            byte[] img = BuildImage(version: 3, imagingTool: 1, revision: 2, tracks: new[] { track });
            StxDiskImage stx = StxDiskImage.Parse(img);
            StxSector sec = stx[0][0];

            Assert.That(sec.HasVariableTime, Is.True);
            Assert.That(sec.TimingData.Length, Is.EqualTo(timingLen), "timing table is (SectorSize/16)*2 bytes");
            Assert.That(sec.TimingData[0], Is.EqualTo((byte)0x00));
            Assert.That(sec.TimingData[1], Is.EqualTo((byte)0x85), "first block's big-endian timing value");
        }

        [Test]
        public void NonVariableSector_HasNoTimingData()
        {
            StxDiskImage stx = StxDiskImage.Parse(BuildImage(3, 1, 0,
                new[] { BuildSimpleTrack(0, 0, 1, 0x10) }));
            Assert.That(stx[0][0].HasVariableTime, Is.False);
            Assert.That(stx[0][0].TimingData.Length, Is.EqualTo(0));
        }
    }
}
