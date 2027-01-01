//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Phase-2 validation of the 1541/1571 GCR media model: the 4→5 GCR codec, the per-sector
    /// track framing (SYNC + header + data), and the read-head's byte/sync recovery as the disk
    /// rotates. These tests are fully deterministic and need NO drive ROM — they exercise the
    /// codec + track model + head directly. The ROM-job-driven read is validated separately in
    /// <see cref="Lle1571DriveTests"/> (and is documented there as the remaining Phase-2 step).
    /// </summary>
    [TestFixture]
    public class GcrTrackTests
    {
        // ── GCR codec ──

        /// <summary>Encoding four bytes and decoding back yields the identical four bytes (atomic 4→5 unit).</summary>
        [Test]
        public void Codec_Encode4Decode4_RoundTrips()
        {
            // Several representative quartets, including all-zero, all-FF and arbitrary data.
            byte[][] cases =
            {
                new byte[] { 0x00, 0x00, 0x00, 0x00 },
                new byte[] { 0xFF, 0xFF, 0xFF, 0xFF },
                new byte[] { 0x08, 0x00, 0x00, 0x12 },
                new byte[] { 0xDE, 0xAD, 0xBE, 0xEF },
                new byte[] { 0x01, 0x23, 0x45, 0x67 },
            };

            Span<byte> gcr = stackalloc byte[5];
            Span<byte> back = stackalloc byte[4];
            for (int c = 0; c < cases.Length; c++)
            {
                GcrCodec.Encode4Bytes(cases[c], gcr);
                bool ok = GcrCodec.Decode4Bytes(gcr, back);
                Assert.That(ok, Is.True, $"case {c}: decode reported invalid GCR for encoder output");
                for (int i = 0; i < 4; i++)
                {
                    Assert.That(back[i], Is.EqualTo(cases[c][i]), $"case {c} byte {i} mismatch");
                }
            }
        }

        /// <summary>A full 256-byte sector payload survives encode→decode unchanged across all 256 byte values.</summary>
        [Test]
        public void Codec_Encode256Decode256_RoundTrips()
        {
            byte[] data = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                data[i] = (byte)(i ^ 0x5A);   // every value appears; deterministic pattern
            }

            byte[] gcr = new byte[320];        // 64 groups × 5
            GcrCodec.EncodeSectorData(data, gcr);

            byte[] back = new byte[256];
            bool ok = GcrCodec.DecodeSectorData(gcr, back);
            Assert.That(ok, Is.True, "256-byte sector decoded with an invalid GCR group");
            Assert.That(back, Is.EqualTo(data), "256-byte sector payload did not round-trip through GCR");
        }

        /// <summary>
        /// The forward GCR codes match the documented 1541 table (the GCR table in the book
        /// Inside Commodore DOS). A few spot checks pin the table so a typo cannot slip in unnoticed.
        /// </summary>
        [Test]
        public void Codec_KnownNibbleEncoding_MatchesTheDosTable()
        {
            // nibble pair {0x0, 0x1, 0x2, 0x3} -> codes 0x0A,0x0B,0x12,0x13 (first 4 of the table).
            // Encode {0x01, 0x23, 0x00, 0x00}: hi/lo nibbles 0,1,2,3,0,0,0,0.
            Span<byte> gcr = stackalloc byte[5];
            GcrCodec.Encode4Bytes(new byte[] { 0x01, 0x23, 0x00, 0x00 }, gcr);

            // Bits MSB-first: 01010 01011 10010 10011 01010 01010 01010 01010
            //                 (0x0A)(0x0B)(0x12)(0x13)(0x0A)(0x0A)(0x0A)(0x0A)
            // Pack the first 40 bits and re-extract the eight 5-bit codes to verify.
            ulong acc = ((ulong)gcr[0] << 32) | ((ulong)gcr[1] << 24) | ((ulong)gcr[2] << 16)
                      | ((ulong)gcr[3] << 8) | gcr[4];
            int[] expected = { 0x0A, 0x0B, 0x12, 0x13, 0x0A, 0x0A, 0x0A, 0x0A };
            for (int i = 0; i < 8; i++)
            {
                int code = (int)((acc >> (35 - i * 5)) & 0x1F);
                Assert.That(code, Is.EqualTo(expected[i]), $"GCR code {i} mismatch");
            }
        }

        // ── Track structure ──

        /// <summary>
        /// A built track contains the SYNC marks and a decodable header for sector 0: the head can
        /// seek past the first SYNC and decode <c>{$08, checksum, sector=0, track}</c>.
        /// </summary>
        [Test]
        public void BuildTrack_Sector0_HasSyncAndDecodableHeader()
        {
            const int track = 18;
            const int sectors = 19;          // track 18 has 19 sectors
            const byte id1 = (byte)'R';
            const byte id2 = (byte)'C';

            byte[] raw = new byte[sectors * 256];
            for (int s = 0; s < sectors; s++)
            {
                for (int i = 0; i < 256; i++)
                {
                    raw[s * 256 + i] = (byte)((s + i) & 0xFF);
                }
            }

            byte[] trackBytes = GcrDisk.BuildTrack(track, sectors, raw, id1, id2);
            GcrTrack gcr = new GcrTrack(trackBytes);

            // Seek past the first SYNC: the head should land on the header block of sector 0.
            int pos = gcr.SeekPastNextSync();
            Assert.That(pos, Is.GreaterThanOrEqualTo(0), "no SYNC found in the built track");

            // Read the 10 header GCR bytes and decode them.
            Span<byte> hdrGcr = stackalloc byte[10];
            for (int i = 0; i < 10; i++)
            {
                hdrGcr[i] = gcr.ReadNextByte(out _);
            }
            Span<byte> hdr0 = stackalloc byte[4];
            Span<byte> hdr1 = stackalloc byte[4];
            GcrCodec.Decode4Bytes(hdrGcr.Slice(0, 5), hdr0);
            GcrCodec.Decode4Bytes(hdrGcr.Slice(5, 5), hdr1);

            Assert.That(hdr0[0], Is.EqualTo(0x08), "header block id byte should be $08");
            Assert.That(hdr0[2], Is.EqualTo(0), "first sector header should be sector 0");
            Assert.That(hdr0[3], Is.EqualTo((byte)track), "header track byte mismatch");
            Assert.That(hdr0[1], Is.EqualTo(GcrCodec.HeaderChecksum(0, track, id1, id2)), "header checksum mismatch");
            Assert.That(hdr1[0], Is.EqualTo(id2), "header id2 mismatch");
            Assert.That(hdr1[1], Is.EqualTo(id1), "header id1 mismatch");
            Assert.That(hdr1[2], Is.EqualTo(0x0F), "header pad byte should be $0F");
        }

        /// <summary>
        /// Rotating over a built track and decoding the data block for sector 0 yields the original
        /// 256 sector bytes (the head-level read the drive ROM would perform): seek past the data
        /// SYNC, read 325 GCR bytes, decode, and check the $07 id, checksum and payload.
        /// </summary>
        [Test]
        public void ReadHead_DataBlock_DecodesToOriginalSector()
        {
            const int track = 1;
            const int sectors = 21;          // track 1 has 21 sectors
            const byte id1 = (byte)'A';
            const byte id2 = (byte)'B';

            byte[] raw = new byte[sectors * 256];
            for (int i = 0; i < 256; i++)
            {
                raw[i] = (byte)(255 - i);     // sector 0 = descending ramp (recognisable)
            }

            byte[] trackBytes = GcrDisk.BuildTrack(track, sectors, raw, id1, id2);
            GcrTrack gcr = new GcrTrack(trackBytes);

            // Sector 0 = SYNC + header(10) + gap + SYNC + data(325). Seek past SYNC #1 (header),
            // skip the 10 header bytes + gap, then seek past SYNC #2 to land on the data block.
            int hdrPos = gcr.SeekPastNextSync();
            Assert.That(hdrPos, Is.GreaterThanOrEqualTo(0));
            int dataPos = gcr.SeekPastNextSync();
            Assert.That(dataPos, Is.GreaterThanOrEqualTo(0), "no data SYNC found after header");

            // Read the 325 data GCR bytes and decode to the 260-byte raw data buffer.
            byte[] dataGcr = new byte[325];
            for (int i = 0; i < 325; i++)
            {
                dataGcr[i] = gcr.ReadNextByte(out _);
            }
            byte[] decoded = new byte[260];
            // Decode 65 groups of 5→4.
            Span<byte> grp = stackalloc byte[4];
            for (int g = 0; g < 65; g++)
            {
                GcrCodec.Decode4Bytes(new ReadOnlySpan<byte>(dataGcr, g * 5, 5), grp);
                for (int j = 0; j < 4; j++)
                {
                    decoded[g * 4 + j] = grp[j];
                }
            }

            Assert.That(decoded[0], Is.EqualTo(0x07), "data block id byte should be $07");
            // decoded[1..256] are the 256 payload bytes.
            for (int i = 0; i < 256; i++)
            {
                Assert.That(decoded[1 + i], Is.EqualTo(raw[i]), $"sector payload byte {i} mismatch");
            }
            // decoded[257] is the data checksum.
            Assert.That(decoded[257], Is.EqualTo(GcrCodec.DataChecksum(new ReadOnlySpan<byte>(raw, 0, 256))),
                "data checksum mismatch");
        }

        /// <summary>
        /// SYNC detection: a built track raises <see cref="GcrTrack.SyncFound"/> over its $FF SYNC
        /// runs and clears it over data, and the head never reports a byte while inside a SYNC run.
        /// </summary>
        [Test]
        public void ReadHead_SyncDetection_FiresOverSyncRuns()
        {
            byte[] raw = new byte[21 * 256];
            byte[] trackBytes = GcrDisk.BuildTrack(1, 21, raw, (byte)'A', (byte)'B');
            GcrTrack gcr = new GcrTrack(trackBytes);

            bool sawSync = false;
            bool sawData = false;
            // Walk one full revolution bit-by-bit, observing the sync line transitions.
            for (int i = 0; i < trackBytes.Length * 8; i++)
            {
                gcr.AdvanceBits(1);
                if (gcr.SyncFound)
                {
                    sawSync = true;
                    // Inside a sync run the head must not present a completed byte.
                    Assert.That(gcr.ByteReady, Is.False, "a byte was reported while inside a SYNC run");
                }
                else
                {
                    sawData = true;
                }
            }
            Assert.That(sawSync, Is.True, "no SYNC run detected over a full revolution");
            Assert.That(sawData, Is.True, "the whole track looked like SYNC — framing is broken");
        }

        // ── d64 → GCR disk integration (deterministic, no ROM) ──

        /// <summary>
        /// Build a synthetic 35-track <c>.d64</c>, convert it to a <see cref="GcrDisk"/>, seek the
        /// head to a chosen track, and prove the rotating head's data blocks decode back to the
        /// exact raw sectors of the source image. This is the honest Phase-2 integration anchor at
        /// the head level (the ROM-job-driven read is the remaining step, see the drive tests).
        /// </summary>
        [Test]
        public void GcrDisk_FromD64_HeadDecodesRawSectors()
        {
            byte[] d64 = SyntheticD64.Build(out byte id1, out byte id2);
            CbmDiskImage image = new CbmDiskImage(d64);
            GcrDisk disk = GcrDisk.FromCbmImage(image);

            Assert.That(disk.TrackCount, Is.EqualTo(35));

            // Verify sectors on a representative track in each density zone.
            int[] tracksToCheck = { 1, 18, 25, 31 };
            for (int ti = 0; ti < tracksToCheck.Length; ti++)
            {
                int track = tracksToCheck[ti];
                int sectors = CbmDiskImage.SectorsOnTrack(track);
                disk.SeekTrack(track);
                GcrTrack gcr = disk.CurrentTrackData;

                // Decode every sector's data block off the rotating track and compare to source.
                for (int s = 0; s < sectors; s++)
                {
                    byte[] expected = new byte[256];
                    image.ReadRawSector(track, s, expected);

                    byte[] got = DecodeSectorViaHead(gcr, s, track, id1, id2);
                    Assert.That(got, Is.EqualTo(expected),
                        $"track {track} sector {s}: head-decoded payload != source .d64 sector");
                }
            }
        }

        // Spin the rotating head until it lands on the header for the wanted sector, then decode
        // the following data block — the byte-for-byte read the drive controller does in hardware.
        private static byte[] DecodeSectorViaHead(GcrTrack gcr, int wantedSector, int track, byte id1, byte id2)
        {
            gcr.ResetHead();
            int guard = 0;
            int maxFrames = 64;
            while (guard++ < maxFrames)
            {
                // Seek past a SYNC, decode the header that follows.
                if (gcr.SeekPastNextSync() < 0)
                {
                    break;
                }
                Span<byte> hdrGcr = stackalloc byte[10];
                for (int i = 0; i < 10; i++)
                {
                    hdrGcr[i] = gcr.ReadNextByte(out _);
                }
                Span<byte> hdr0 = stackalloc byte[4];
                GcrCodec.Decode4Bytes(hdrGcr.Slice(0, 5), hdr0);
                if (hdr0[0] != 0x08)
                {
                    continue; // this SYNC fronted a data block, not a header; keep spinning
                }
                if (hdr0[2] != (byte)wantedSector)
                {
                    continue; // a different sector's header
                }

                // Found the wanted header. The very next SYNC fronts this sector's data block.
                if (gcr.SeekPastNextSync() < 0)
                {
                    break;
                }
                byte[] dataGcr = new byte[325];
                for (int i = 0; i < 325; i++)
                {
                    dataGcr[i] = gcr.ReadNextByte(out _);
                }
                byte[] decoded = new byte[260];
                Span<byte> grp = stackalloc byte[4];
                for (int g = 0; g < 65; g++)
                {
                    GcrCodec.Decode4Bytes(new ReadOnlySpan<byte>(dataGcr, g * 5, 5), grp);
                    for (int j = 0; j < 4; j++)
                    {
                        decoded[g * 4 + j] = grp[j];
                    }
                }

                byte[] payload = new byte[256];
                Array.Copy(decoded, 1, payload, 0, 256);
                return payload;
            }
            Assert.Fail($"sector {wantedSector} not found on track {track} within {maxFrames} frames");
            return Array.Empty<byte>();
        }

        /// <summary>
        /// The head must ACCUMULATE single half-track steps. The 1541/1571 stepper moves one
        /// half-track per coil-phase change and the ROM seeks by issuing one half-step at a time;
        /// it takes TWO half-steps to cross a full track. A regression guard for the bug where
        /// <see cref="GcrDisk.StepHalfTracks"/> computed <c>currentTrack + halfTracks/2</c> fresh
        /// per call, so a single half-step (±1) truncated to 0 and the head NEVER moved no matter how
        /// many single half-steps were issued — which left a genuine-ROM directory/file seek stuck on
        /// the wrong track and broke the over-the-bus LOAD.
        /// </summary>
        [Test]
        public void StepHalfTracks_SingleHalfStepsAccumulate_AcrossFullTracks()
        {
            byte[] d64 = SyntheticD64.Build(out _, out _);
            GcrDisk disk = GcrDisk.FromCbmImage(new CbmDiskImage(d64));
            disk.SeekTrack(1);
            Assert.That(disk.CurrentTrack, Is.EqualTo(1));

            // One half-step stays on the same full track (the in-between half-track has no data)...
            disk.StepHalfTracks(+1);
            Assert.That(disk.CurrentTrack, Is.EqualTo(1), "one half-step must not cross a full track");

            // ...but a SECOND half-step in the same direction crosses to the next full track.
            disk.StepHalfTracks(+1);
            Assert.That(disk.CurrentTrack, Is.EqualTo(2), "two half-steps must cross one full track");

            // A 17-track seek issued as 34 single half-steps (track 1 -> 18, the directory track).
            disk.SeekTrack(1);
            for (int i = 0; i < 34; i++)
            {
                disk.StepHalfTracks(+1);
            }
            Assert.That(disk.CurrentTrack, Is.EqualTo(18), "34 single half-steps up from track 1 must reach track 18");

            // And back down 34 single half-steps to track 1.
            for (int i = 0; i < 34; i++)
            {
                disk.StepHalfTracks(-1);
            }
            Assert.That(disk.CurrentTrack, Is.EqualTo(1), "34 single half-steps down must return to track 1");

            // The head clamps at the rim (track 1) — extra down-steps cannot go below track 1.
            for (int i = 0; i < 10; i++)
            {
                disk.StepHalfTracks(-1);
            }
            Assert.That(disk.CurrentTrack, Is.EqualTo(1), "the head must clamp at track 1 (the rim stop)");

            // After bumping the rim, two half-steps up still cleanly cross to track 2 (the accumulator
            // was clamped, not left with a stale odd residue that would swallow the next half-step).
            disk.StepHalfTracks(+1);
            disk.StepHalfTracks(+1);
            Assert.That(disk.CurrentTrack, Is.EqualTo(2), "stepping up after a rim bump must accumulate cleanly");
        }
    }
}
