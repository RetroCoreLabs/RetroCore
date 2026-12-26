//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroIO.Storage.Ckd;

namespace RetroCore.Devices.S370.Dasd.Tests
{
    /// <summary>
    /// Record overflow (GA26-1592-5 pages 67-68, GA26-1661-9 pages 5-3 to 5-6), through the real
    /// <see cref="S370ChannelSubsystem"/>. The tracks copy the shape measured on the TK5 paging
    /// volume (a 3350): four 4096-byte records, then the first 1366-byte segment of a fifth one
    /// flagged as overflow, whose other 2730 bytes are record 1 of the next track.
    /// </summary>
    [TestFixture]
    public sealed class S370DasdOverflowTests
    {
        private const byte CeDe = 0x0C;
        private const byte Uc = 0x02;
        private const int First = 1366;
        private const int Second = 2730;

        [Test]
        public void Search_id_finds_an_overflow_segment_and_write_data_goes_on_into_the_next_track()
        {
            // The TK5 paging chain: Seek, Search ID Equal on the flagged segment, TIC, Write Data
            // of 4096 bytes, then a Search ID Equal on the NEXT track with no Seek Head between.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            WriteOverflowPair(rig, 1, 5);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 5);
            rig.Bytes(0x510, 0, 1, 0, 5, 5);
            rig.Bytes(0x518, 0, 1, 0, 6, 2);
            for (int i = 0; i < 4096; i++) rig.Memory[0x1000 + i] = (byte)(i * 7);
            for (int i = 0; i < 4096; i++) rig.Memory[0x3000 + i] = 0xA5;
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.WriteData, 0x1000, DasdTestRig.CC, 4096);
            rig.Ccw(0x120, S370DasdCommand.SearchIdEqual, 0x518, DasdTestRig.CC, 5);
            rig.Ccw(0x128, DasdTestRig.TIC, 0x120, 0, 0);
            rig.Ccw(0x130, S370DasdCommand.WriteData, 0x3000, 0, 4096);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe), "no unit check: the search compares the count without the flag, the write runs on at index");
            Assert.That(rig.Disk.Head, Is.EqualTo(6), "the head address went up by one at index");

            byte[] whole = new byte[4096];
            Array.Copy(rig.Memory, 0x1000, whole, 0, 4096);
            Assert.That(Data(rig, 1, 5, 5), Is.EqualTo(whole.AsSpan(0, First).ToArray()), "first segment: the first 1366 bytes");
            Assert.That(Data(rig, 1, 6, 1), Is.EqualTo(whole.AsSpan(First, Second).ToArray()), "second segment: record 1 of the next track");
            Assert.That(Data(rig, 1, 6, 2), Is.EqualTo(Fill(0xA5, 4096)), "the next search on head 6 found record 2");
        }

        [Test]
        public void Read_data_of_an_overflow_record_returns_every_segment_as_one_data_area()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            byte[] logical = WriteOverflowPair(rig, 1, 5);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 5);
            rig.Bytes(0x510, 0, 1, 0, 5, 5);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.ReadData, 0x1000, 0, 4096);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe));
            Assert.That((ushort)csw, Is.EqualTo(0), "all 4096 bytes moved, residual 0");
            Assert.That(rig.Slice(0x1000, 4096), Is.EqualTo(logical));
        }

        [Test]
        public void Read_count_gives_the_count_without_the_overflow_flag()
        {
            // The flag is in the flag byte, not in the count area (GA26-1592-5 page 58).
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            WriteOverflowPair(rig, 1, 5);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 5);
            rig.Bytes(0x510, 0, 1, 0, 5, 4);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.ReadData, 0x1000, DasdTestRig.CC, 4096);
            rig.Ccw(0x120, S370DasdCommand.ReadCount, 0x600, 0, 8);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(0x600, 8), Is.EqualTo(new byte[] { 0, 1, 0, 5, 5, 0, 0x05, 0x56 }), "CC 0001 HH 0005 R 5 KL 0 DL 1366");
        }

        [Test]
        public void Overflow_with_head_switching_inhibited_is_file_protected_and_operation_incomplete()
        {
            // File mask bits 3-4 = 11 (GA26-1592-5 page 28); Figure 24 bit 5 with bit 7, byte 3 = 06.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            WriteOverflowPair(rig, 1, 5);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 5);
            rig.Bytes(0x508, 0x18);
            rig.Bytes(0x510, 0, 1, 0, 5, 5);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            rig.Ccw(0x120, S370DasdCommand.ReadData, 0x1000, 0, 4096);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw) & Uc, Is.EqualTo(Uc));
            Assert.That((ushort)csw, Is.EqualTo(4096 - First), "only the first segment was moved");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[1], Is.EqualTo(0x05), "byte 1 bit 5 file protected + bit 7 operation incomplete");
            Assert.That(sense[3], Is.EqualTo(0x06), "byte 3 restart command: a read");
            Assert.That(sense[6] & 0x1F, Is.EqualTo(5), "byte 6 head: no switch happened");
        }

        [Test]
        public void Overflow_past_the_last_head_is_end_of_cylinder_and_operation_incomplete()
        {
            // GA26-1661-9 page 9-3: byte 1 bit 2 with bit 7; page 9-5 byte 3 = 05 for a write.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            int last = rig.Image.Heads - 1;
            WriteOverflowPair(rig, 1, last - 1);
            var b = new CkdTrackBuilder(1, last, rig.Image.TrackSize);
            b.AddRecord0();
            b.AddRecord(1, ReadOnlySpan<byte>.Empty, new byte[First]);
            rig.Image.WriteTrack(1, last, b.Finish().Span);
            SetOverflowFlag(rig, 1, last, 1);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, (byte)(last - 1));
            rig.Bytes(0x510, 0, 1, 0, (byte)(last - 1), 5);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.WriteData, 0x1000, 0, 8192);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw) & Uc, Is.EqualTo(Uc));
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[1], Is.EqualTo(0x21), "byte 1 bit 2 end of cylinder + bit 7 operation incomplete");
            Assert.That(sense[3], Is.EqualTo(0x05), "byte 3 restart command: a write");
            Assert.That(sense[6] & 0x1F, Is.EqualTo(last), "byte 6 head: updated by the overflow head switch");
        }

        [Test]
        public void Write_special_ckd_formats_segments_that_read_back_as_one_record()
        {
            // GA26-1661-9 Figure 5-2 "Formatting" program: Write Special CKD on head 1, Seek Head,
            // Search ID R0, Write CKD (last segment) on head 2; then Read Data of the whole record.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            var b = new CkdTrackBuilder(1, 1, rig.Image.TrackSize);
            b.AddRecord0();
            rig.Image.WriteTrack(1, 1, b.Finish().Span);
            b = new CkdTrackBuilder(1, 2, rig.Image.TrackSize);
            b.AddRecord0();
            rig.Image.WriteTrack(1, 2, b.Finish().Span);
            for (int i = 0; i < 300; i++) rig.Memory[0x1008 + i] = (byte)(i + 1);
            rig.Bytes(0x1000, 0, 1, 0, 1, 1, 0, 0x00, 0x64);       // segment 1: R1, DL 100
            rig.Bytes(0x2000, 0, 1, 0, 2, 1, 0, 0x00, 0xC8);       // last segment: R1, DL 200
            Array.Copy(rig.Memory, 0x1008 + 100, rig.Memory, 0x2008, 200);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 1);
            rig.Bytes(0x508, 0xC0);
            rig.Bytes(0x510, 0, 1, 0, 1, 0);
            rig.Bytes(0x518, 0, 0, 0, 1, 0, 2);
            rig.Bytes(0x520, 0, 1, 0, 2, 0);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            rig.Ccw(0x120, S370DasdCommand.WriteSpecialCkd, 0x1000, DasdTestRig.CC, 108);
            rig.Ccw(0x128, S370DasdCommand.SeekHead, 0x518, DasdTestRig.CC, 6);
            rig.Ccw(0x130, S370DasdCommand.SearchIdEqual, 0x520, DasdTestRig.CC, 5);
            rig.Ccw(0x138, DasdTestRig.TIC, 0x130, 0, 0);
            rig.Ccw(0x140, S370DasdCommand.WriteCkd, 0x2000, 0, 208);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));

            // Let the storage control finish erasing the rest of the track (GA26-1592-5 page 19:
            // a new chain before that gets control unit busy): one revolution.
            rig.Tick(20_000_000);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Bytes(0x510, 0, 1, 0, 1, 1);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.ReadData, 0x4000, 0, 300);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(0x4000, 300), Is.EqualTo(rig.Slice(0x1008, 300)), "100 bytes from head 1, 200 from head 2");
            Assert.That(rig.Disk.Head, Is.EqualTo(2));
        }

        [Test]
        public void Write_special_ckd_on_a_3380_is_command_reject()
        {
            // GA26-1661-9 page 4-81: "This command is not valid for 3375s and 3380s."
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.Ccw(0x100, S370DasdCommand.WriteSpecialCkd, 0x1000, 0, 16);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x80), "command reject");
            Assert.That(sense[7], Is.EqualTo(0x00), "page 12-12: format 0 message 0, an invalid command (not message 2, a wrong sequence)");
        }

        [Test]
        public void Write_special_ckd_after_a_search_on_an_overflow_segment_is_rejected_on_the_3880()
        {
            // GA26-1661-9 page 4-81: "may not be chained from a search command that operated on
            // an overflow record segment".
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            WriteOverflowPair(rig, 1, 5);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 5);
            rig.Bytes(0x508, 0xC0);
            rig.Bytes(0x510, 0, 1, 0, 5, 5);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            rig.Ccw(0x120, S370DasdCommand.WriteSpecialCkd, 0x1000, 0, 16);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            Assert.That(Sense(rig, 24)[0], Is.EqualTo(0x80), "command reject in initial status");
        }

        /// <summary>Head <paramref name="head"/>: R1-R4 of 4096 and R5 the flagged first segment; head + 1: R1 the last segment, R2-R4 of 4096.</summary>
        private static byte[] WriteOverflowPair(DasdTestRig rig, int cylinder, int head)
        {
            byte[] logical = new byte[4096];
            for (int i = 0; i < logical.Length; i++) logical[i] = (byte)((i * 13) + 1);
            var b = new CkdTrackBuilder(cylinder, head, rig.Image.TrackSize);
            b.AddRecord0();
            for (int r = 1; r <= 4; r++) b.AddRecord((byte)r, ReadOnlySpan<byte>.Empty, Fill((byte)r, 4096));
            b.AddRecord(5, ReadOnlySpan<byte>.Empty, logical.AsSpan(0, First));
            rig.Image.WriteTrack(cylinder, head, b.Finish().Span);
            SetOverflowFlag(rig, cylinder, head, 5);

            if (head + 1 < rig.Image.Heads)
            {
                b = new CkdTrackBuilder(cylinder, head + 1, rig.Image.TrackSize);
                b.AddRecord0();
                b.AddRecord(1, ReadOnlySpan<byte>.Empty, logical.AsSpan(First, Second));
                for (int r = 2; r <= 4; r++) b.AddRecord((byte)r, ReadOnlySpan<byte>.Empty, Fill((byte)(r + 10), 4096));
                rig.Image.WriteTrack(cylinder, head + 1, b.Finish().Span);
            }

            return logical;
        }

        /// <summary>Set the image format's overflow flag (top bit of the count's cylinder) on one record.</summary>
        private static void SetOverflowFlag(DasdTestRig rig, int cylinder, int head, int index)
        {
            byte[] track = rig.Image.ReadTrack(cylinder, head);
            Assert.That(CkdTrack.TryGetRecordAt(track, index, out CkdRecord r), Is.True);
            track[r.CountOffset] |= 0x80;
            rig.Image.WriteTrack(cylinder, head, track);
        }

        private static byte[] Data(DasdTestRig rig, int cylinder, int head, int record)
        {
            byte[] track = rig.Image.ReadTrack(cylinder, head);
            Assert.That(CkdTrack.TryGetRecordAt(track, record, out CkdRecord r), Is.True);
            return r.Data(track).ToArray();
        }

        private static byte[] Fill(byte value, int n)
        {
            byte[] b = new byte[n];
            Array.Fill(b, value);
            return b;
        }

        private static int Status(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static byte[] Sense(DasdTestRig rig, int count)
        {
            rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, DasdTestRig.SLI, (ushort)count);
            Assert.That(Status(rig.Run(0x300)), Is.EqualTo(CeDe));
            return rig.Slice(0x900, count);
        }
    }
}
