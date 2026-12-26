//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroIO.Storage.Ckd;

namespace RetroCore.Devices.S370.Dasd.Tests
{
    /// <summary>
    /// The extended count-key-data commands of the 3990, from the Memorex 3890-2 Product Reference
    /// Manual 3890-2.01-00 (page numbers in the tests) and the SVA reference MP4005C.
    /// </summary>
    [TestFixture]
    public sealed class S370Dasd3990EckdTests
    {
        private const int CeDe = 0x0C;
        private const int CeDeUc = 0x0E;
        private const byte Mt = 0x80;
        private const uint Program = 0x100;
        private const uint Buffer = 0x2000;

        [Test]
        public void Read_domain_reads_the_records_and_goes_on_to_the_next_track()
        {
            // Operation 16 (Read), page 3-20; two records on track 1/0, one on track 1/1.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x47, 0x16, 0x00, 3, 1, 0, 1, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData | Mt, Buffer, 100, true);
            Ccw(rig, 3, S370DasdCommand.ReadData | Mt, Buffer + 0x100, 100, true);
            Ccw(rig, 4, S370DasdCommand.ReadCkd | Mt, Buffer + 0x200, 108, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Buffer, 100), Is.EqualTo(Fill(0x11, 100)), "record 1 of track 0");
            Assert.That(rig.Slice(Buffer + 0x100, 100), Is.EqualTo(Fill(0x12, 100)), "record 2 of track 0");
            Assert.That(rig.Slice(Buffer + 0x200, 8), Is.EqualTo(new byte[] { 0, 1, 0, 1, 1, 0, 0, 100 }), "count of record 1 of track 1");
            Assert.That(rig.Slice(Buffer + 0x208, 100), Is.EqualTo(Fill(0x21, 100)));
        }

        [Test]
        public void Read_domain_with_data_orientation_starts_after_the_record_searched()
        {
            // Page 3-13: data orientation, the next record is processed.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x80 | 0x06, 0x00, 1, 1, 0, 1, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData, Buffer, 100, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Buffer, 100), Is.EqualTo(Fill(0x12, 100)));
        }

        [Test]
        public void Read_domain_stops_at_the_end_of_the_extent_with_the_records_left_in_byte_3()
        {
            // SVA reference pages 27, 152.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x16, 0x00, 3, 1, 0, 2, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData | Mt, Buffer, 100, true);
            Ccw(rig, 3, S370DasdCommand.ReadData | Mt, Buffer + 0x100, 100, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDeUc));
            byte[] sense = Sense(rig);
            Assert.That(sense[1], Is.EqualTo(0x04), "file protected");
            Assert.That(sense[3], Is.EqualTo(2), "two of three records remain");
        }

        [Test]
        public void Read_count_suffix_is_the_last_command_of_the_domain()
        {
            // Page 3-10 byte 1 bit 7.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x16, 0x01, 2, 1, 0, 1, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData | Mt, Buffer, 100, true);
            Ccw(rig, 3, S370DasdCommand.ReadCount | Mt, Buffer + 0x100, 8, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Buffer + 0x100, 8), Is.EqualTo(new byte[] { 0, 1, 0, 0, 2, 0, 0, 100 }));

            Ccw(rig, 3, S370DasdCommand.ReadData | Mt, Buffer + 0x100, 100, false);
            AssertReject(rig, rig.Run(Program), 2, "a Read Data where the Read Count must be");
        }

        [Test]
        public void Update_writes_write_the_records_in_order_across_the_track_end()
        {
            // Operation 01, pages 3-14 to 3-16, 3-69.
            using DasdTestRig rig = Rig();
            Extent(rig, 0x80, 1, 0, 1, 14, 100);
            Locate(rig, 0x47, 0x01, 0x80, 3, 1, 0, 1, 100);
            Ccw(rig, 2, S370DasdCommand.WriteUpdateData, 0x3000, 100, true);
            Ccw(rig, 3, S370DasdCommand.WriteUpdateData, 0x3100, 100, true);
            Ccw(rig, 4, S370DasdCommand.WriteUpdateData, 0x3200, 100, false);
            rig.Bytes(0x3000, Fill(0xA1, 100));
            rig.Bytes(0x3100, Fill(0xA2, 100));
            rig.Bytes(0x3200, Fill(0xA3, 100));
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(Data(rig, 1, 0, 1), Is.EqualTo(Fill(0xA1, 100)));
            Assert.That(Data(rig, 1, 0, 2), Is.EqualTo(Fill(0xA2, 100)));
            Assert.That(Data(rig, 1, 1, 1), Is.EqualTo(Fill(0xA3, 100)));
        }

        [Test]
        public void Update_write_of_another_length_is_invalid_track_format_and_not_written()
        {
            // Page 3-16.
            using DasdTestRig rig = Rig();
            Extent(rig, 0x80, 1, 0, 1, 0, 100);
            Locate(rig, 0x47, 0x01, 0x80, 1, 1, 0, 1, 50);
            Ccw(rig, 2, S370DasdCommand.WriteUpdateData, 0x3000, 50, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDeUc));
            Assert.That(Sense(rig)[1] & 0x40, Is.EqualTo(0x40), "invalid track format");
            Assert.That(Data(rig, 1, 0, 1), Is.EqualTo(Fill(0x11, 100)));
        }

        [Test]
        public void Format_domain_writes_records_and_the_next_track()
        {
            // Operation 03, pages 3-16, 3-17, 3-68.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x47, 0x03, 0x80, 2, 1, 0, 0, 12);
            Ccw(rig, 2, S370DasdCommand.WriteCkd, 0x3000, 12, true);
            Ccw(rig, 3, S370DasdCommand.WriteCkdNextTrack, 0x3100, 12, false);
            rig.Bytes(0x3000, 0, 1, 0, 0, 1, 0, 0, 4, 1, 2, 3, 4);
            rig.Bytes(0x3100, 0, 1, 0, 1, 1, 0, 0, 4, 5, 6, 7, 8);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(Data(rig, 1, 0, 1), Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
            Assert.That(Records(rig, 1, 0), Is.EqualTo(2), "the rest of track 0 is erased");
            Assert.That(Data(rig, 1, 1, 1), Is.EqualTo(new byte[] { 5, 6, 7, 8 }));
        }

        [Test]
        public void Write_track_formats_the_whole_track()
        {
            // Operation 0B, pages 3-18, 3-19.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x47, 0x0B, 0x80, 2, 1, 0, 0, 12);
            Ccw(rig, 2, S370DasdCommand.WriteData, 0x3000, 8, true);
            Ccw(rig, 3, S370DasdCommand.WriteCkd, 0x3100, 12, false);
            rig.Bytes(0x3000, 9, 9, 9, 9, 9, 9, 9, 9);
            rig.Bytes(0x3100, 0, 1, 0, 0, 1, 0, 0, 4, 1, 2, 3, 4);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(Data(rig, 1, 0, 0), Is.EqualTo(Fill(9, 8)));
            Assert.That(Data(rig, 1, 0, 1), Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
            Assert.That(Records(rig, 1, 0), Is.EqualTo(2));
        }

        [Test]
        public void Write_track_of_record_0_alone_erases_the_rest()
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x47, 0x0B, 0x80, 1, 1, 0, 0, 8);
            Ccw(rig, 2, S370DasdCommand.WriteData, 0x3000, 8, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(Records(rig, 1, 0), Is.EqualTo(1));
        }

        [Test]
        public void Read_track_gives_every_record_then_a_count_of_ff()
        {
            // Pages 3-60, 3-61: home address orientation starts with record 0; the second one is the next track.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x47, 0x40 | 0x0C, 0x00, 2, 1, 0, 0, 0);
            Ccw(rig, 2, S370DasdCommand.ReadTrack, Buffer, 4000, true, true);
            Ccw(rig, 3, S370DasdCommand.ReadTrack, Buffer + 0x1000, 4000, false, true);
            ulong csw = rig.Run(Program);
            Assert.That(Status(csw), Is.EqualTo(CeDe));
            Assert.That(4000 - (int)(csw & 0xFFFF), Is.EqualTo(16 + 108 + 8), "record 0, record 1, the FF count of track 1");
            byte[] t0 = rig.Slice(Buffer, 16 + 108 + 108 + 8);
            Assert.That(t0.AsSpan(0, 8).ToArray(), Is.EqualTo(new byte[] { 0, 1, 0, 0, 0, 0, 0, 8 }));
            Assert.That(t0.AsSpan(16, 8).ToArray(), Is.EqualTo(new byte[] { 0, 1, 0, 0, 1, 0, 0, 100 }));
            Assert.That(t0.AsSpan(16 + 108 + 8, 100).ToArray(), Is.EqualTo(Fill(0x12, 100)));
            Assert.That(t0.AsSpan(16 + 216, 8).ToArray(), Is.EqualTo(Fill(0xFF, 8)));
        }

        [Test]
        public void Read_track_outside_its_domain_is_invalid_sequence()
        {
            using DasdTestRig rig = Rig();
            rig.Ccw(Program, S370DasdCommand.ReadTrack, Buffer, 0, 8);
            AssertReject(rig, rig.Run(Program), 2, "page 3-60");
        }

        [Test]
        public void A_search_without_a_match_is_no_record_found()
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x06, 0x00, 1, 1, 0, 9, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData, Buffer, 100, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDeUc));
            Assert.That(Sense(rig)[1], Is.EqualTo(0x08), "page 3-13");
        }

        [Test]
        public void Orient_ends_its_domain_at_once()
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x00, 0x00, 0, 1, 0, 2, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData, Buffer, 100, true);
            Ccw(rig, 3, S370DasdCommand.NoOperation, 0, 1, false, true);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Buffer, 100), Is.EqualTo(Fill(0x12, 100)), "oriented to record 2");
        }

        [Test]
        public void A_command_that_does_not_belong_to_the_domain_is_invalid_sequence()
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x16, 0x00, 1, 1, 0, 1, 0);
            Ccw(rig, 2, S370DasdCommand.NoOperation, 0, 1, false, true);
            AssertReject(rig, rig.Run(Program), 2, "page 3-13");
        }

        [Test]
        public void Locate_record_extended_works_as_locate_record_with_no_extended_operation()
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x4B, 0x16, 0x00, 1, 1, 0, 2, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData | Mt, Buffer, 100, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Buffer, 100), Is.EqualTo(Fill(0x12, 100)));

            rig.Memory[0x611] = 1;
            AssertReject(rig, rig.Run(Program), 4, "byte 17, an extended operation");
        }

        [TestCase(0x47, 0, 0x02, 4, TestName = "operation 02 does not exist")]
        [TestCase(0x47, 0, 0xC6, 4, TestName = "Read Data with index orientation")]
        [TestCase(0x47, 1, 0x02, 4, TestName = "auxiliary byte reserved bit")]
        [TestCase(0x47, 1, 0x01, 4, TestName = "Read Count suffix with a count of 1")]
        [TestCase(0x47, 2, 0x01, 4, TestName = "byte 2 not zero")]
        [TestCase(0x47, 3, 0x00, 4, TestName = "count zero")]
        [TestCase(0x47, 7, 0x0F, 4, TestName = "head 15")]
        [TestCase(0x47, 13, 0xE0, 4, TestName = "sector 224")]
        [TestCase(0x47, 15, 0x01, 4, TestName = "length without byte 1 bit 0")]
        public void Locate_record_parameters_are_checked(int code, int at, int value, int message)
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, (byte)code, 0x16, 0x00, 1, 1, 0, 1, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData | Mt, Buffer, 100, false);
            rig.Memory[0x600 + at] = (byte)value;
            AssertReject(rig, rig.Run(Program), message, "pages 3-10 to 3-13");
        }

        [TestCase(0, 0x20, TestName = "file mask bit 2")]
        [TestCase(1, 0x40, TestName = "not ECKD mode")]
        [TestCase(1, 0xE0, TestName = "CKD conversion mode")]
        [TestCase(2, 0xFF, TestName = "block size above the longest record")]
        [TestCase(4, 0x01, TestName = "bytes 4-5 not zero")]
        [TestCase(6, 0x01, TestName = "byte 6 not zero")]
        [TestCase(11, 0x0F, TestName = "begin head 15")]
        [TestCase(13, 0x00, TestName = "end before begin")]
        public void Define_extent_parameters_are_checked(int at, int value)
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            rig.Memory[0x500 + at] = (byte)value;
            AssertReject(rig, rig.Run(Program), 4, "pages 3-6 to 3-9");
        }

        [Test]
        public void Define_extent_shorter_than_16_bytes_is_message_3()
        {
            using DasdTestRig rig = Rig();
            rig.Ccw(Program, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.SLI, 15);
            AssertReject(rig, rig.Run(Program), 3, "page 3-5");
        }

        [Test]
        public void Locate_record_without_define_extent_is_message_2()
        {
            using DasdTestRig rig = Rig();
            rig.Ccw(Program, S370DasdCommand.LocateRecord, 0x600, 0, 16);
            AssertReject(rig, rig.Run(Program), 2, "page 3-21");
        }

        [TestCase(0x01, 0x40, TestName = "update writes not permitted")]
        [TestCase(0x03, 0x80, TestName = "format writes not permitted")]
        [TestCase(0x0B, 0x80, TestName = "write track not permitted")]
        public void The_file_mask_forbids_the_write_operation(int operation, int mask)
        {
            using DasdTestRig rig = Rig();
            Extent(rig, (byte)mask, 1, 0, 1, 0);
            Locate(rig, 0x47, (byte)operation, 0x80, 1, 1, 0, 1, 8);
            AssertReject(rig, rig.Run(Program), 2, "pages 3-16 to 3-18");
        }

        [Test]
        public void Seek_outside_the_extent_is_file_protected_with_the_count_in_byte_3()
        {
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0x16, 0x00, 5, 2, 0, 1, 0);
            Ccw(rig, 2, S370DasdCommand.ReadData | Mt, Buffer, 100, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDeUc));
            byte[] sense = Sense(rig);
            Assert.That(sense[1], Is.EqualTo(0x04));
            Assert.That(sense[3], Is.EqualTo(5));
        }

        [TestCase(S370DasdCommand.ReadData)]
        [TestCase(S370DasdCommand.SearchIdEqual)]
        [TestCase(S370DasdCommand.SetSector)]
        [TestCase(S370DasdCommand.ReadHomeAddress)]
        public void A_chain_without_a_seek_is_invalid_sequence(int command)
        {
            using DasdTestRig rig = Rig();
            rig.Ccw(Program, (byte)command, Buffer, DasdTestRig.SLI, 5);
            AssertReject(rig, rig.Run(Program), 2, "page 3-25 and every read, search and Set Sector page");
        }

        [Test]
        public void Home_address_index_orientation_reads_the_home_address_without_another_turn()
        {
            // Operation 16 with index orientation, page 3-20.
            using DasdTestRig rig = Rig();
            Extent(rig, 0xC0, 1, 0, 1, 0);
            Locate(rig, 0x47, 0xC0 | 0x16, 0x00, 2, 1, 0, 0, 0);
            Ccw(rig, 2, S370DasdCommand.ReadHomeAddress, Buffer, 5, true);
            Ccw(rig, 3, S370DasdCommand.ReadRecord0, Buffer + 0x100, 16, false);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Buffer, 5), Is.EqualTo(new byte[] { 0, 0, 1, 0, 0 }));
            Assert.That(rig.Slice(Buffer + 0x100, 8), Is.EqualTo(new byte[] { 0, 1, 0, 0, 0, 0, 0, 8 }));
        }

        [Test]
        public void Seek_gives_one_ending_and_recalibrate_two()
        {
            // Memorex pages 3-23, 3-27.
            using DasdTestRig rig = Rig();
            rig.Bytes(0x500, 0, 0, 0x01, 0x00, 0, 0);
            rig.Ccw(Program, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(Program + 8, S370DasdCommand.ReadHomeAddress, Buffer, 0, 5);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(CeDe));
            Assert.That(rig.Disk.Cylinder, Is.EqualTo(0x100));
            rig.Ccw(Program, S370DasdCommand.Recalibrate, 0, DasdTestRig.SLI, 1);
            Assert.That(Status(rig.Run(Program)), Is.EqualTo(0x08), "channel end");
            Assert.That(Status(rig.WaitInterruption()), Is.EqualTo(0x04), "device end");
            Assert.That(rig.Disk.Cylinder, Is.EqualTo(0));
        }

        [Test]
        public void Mount_raises_attention_device_end_and_unit_exception()
        {
            using DasdTestRig rig = Rig();
            Assert.That(rig.MountStatus, Is.EqualTo(0x85), "Memorex page 3-4, Table 3-2");
        }

        private static DasdTestRig Rig()
        {
            var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", 1113, CkdImageFormat.Compressed);
            rig.WriteTrack(1, 0, (Array.Empty<byte>(), Fill(0x11, 100)), (Array.Empty<byte>(), Fill(0x12, 100)));
            rig.WriteTrack(1, 1, (Array.Empty<byte>(), Fill(0x21, 100)));
            return rig;
        }

        private static void Extent(DasdTestRig rig, byte mask, int bc, int bh, int ec, int eh, int blockSize = 0)
        {
            rig.Bytes(0x500, mask, 0xC0, (byte)(blockSize >> 8), (byte)blockSize, 0, 0, 0, 0, (byte)(bc >> 8), (byte)bc, 0, (byte)bh, (byte)(ec >> 8), (byte)ec, 0, (byte)eh);
            rig.Ccw(Program, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
        }

        private static void Locate(DasdTestRig rig, byte code, byte operation, byte auxiliary, byte count, int c, int h, int r, int length)
        {
            rig.Bytes(0x600, new byte[20]);
            rig.Bytes(0x600, operation, auxiliary, 0, count, (byte)(c >> 8), (byte)c, 0, (byte)h, (byte)(c >> 8), (byte)c, 0, (byte)h, (byte)r, 0xFF, (byte)(length >> 8), (byte)length);
            rig.Ccw(Program + 8, code, 0x600, DasdTestRig.CC, (ushort)(code == 0x4B ? 20 : 16));
        }

        private static void Ccw(DasdTestRig rig, int index, byte command, uint data, int count, bool chain, bool sli = false)
        {
            rig.Ccw(Program + ((uint)index * 8), command, data, (byte)((chain ? DasdTestRig.CC : 0) | (sli ? DasdTestRig.SLI : 0)), (ushort)count);
        }

        private static void AssertReject(DasdTestRig rig, ulong csw, int message, string where)
        {
            Assert.That(Status(csw), Is.EqualTo(CeDeUc), where);
            byte[] sense = Sense(rig);
            Assert.That(sense[0], Is.EqualTo(0x80), where);
            Assert.That(sense[7], Is.EqualTo(message), where);
        }

        private static byte[] Sense(DasdTestRig rig)
        {
            rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, 0, 32);
            Assert.That(Status(rig.Run(0x300)), Is.EqualTo(CeDe));
            return rig.Slice(0x900, 32);
        }

        private static int Status(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static byte[] Fill(byte value, int count)
        {
            byte[] b = new byte[count];
            b.AsSpan().Fill(value);
            return b;
        }

        private static int Records(DasdTestRig rig, int cylinder, int head)
        {
            byte[] image = new byte[rig.Image.TrackSize];
            rig.Image.ReadTrack(cylinder, head, image);
            return CountRecords(image, -1, out _);
        }

        private static byte[] Data(DasdTestRig rig, int cylinder, int head, int record)
        {
            byte[] image = new byte[rig.Image.TrackSize];
            rig.Image.ReadTrack(cylinder, head, image);
            CountRecords(image, record, out byte[] data);
            return data;
        }

        private static int CountRecords(byte[] image, int wanted, out byte[] data)
        {
            data = Array.Empty<byte>();
            int at = 5;
            int n = 0;
            while (!image.AsSpan(at, 8).SequenceEqual(Fill(0xFF, 8)))
            {
                int key = image[at + 5];
                int length = (image[at + 6] << 8) | image[at + 7];
                if (image[at + 4] == wanted) data = image.AsSpan(at + 8 + key, length).ToArray();
                at += 8 + key + length;
                n++;
            }

            return n;
        }
    }
}
