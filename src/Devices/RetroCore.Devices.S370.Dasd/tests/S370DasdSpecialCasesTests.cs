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
    /// Home address writes, diagnostic and subsystem commands, usage counters, inhibited writes and
    /// the rare endings of reads and writes.
    /// </summary>
    [TestFixture]
    public sealed class S370DasdSpecialCasesTests
    {
        private const int CeDe = 0x0C;
        private const int CeDeUc = 0x0E;
        private const int Uc = 0x02;
        private const uint Out = 0x2000;

        [Test]
        public void Read_only_volume_rejects_a_write_with_equipment_check_and_write_inhibited()
        {
            // GA26-1661-9 page 4-92 for the sense; that a read-only volume answers so is reference behaviour.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.WriteTrack(1, 2, (Array.Empty<byte>(), Fill(0x55, 10)));
            using CkdImage readOnly = OpenReadOnly(rig);
            Position(rig, 1, 2, 1);
            rig.Ccw(0x118, S370DasdCommand.ReadData, Out, DasdTestRig.CC, 10);
            rig.Ccw(0x120, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x128, DasdTestRig.TIC, 0x120, 0, 0);
            rig.Ccw(0x130, S370DasdCommand.WriteData, Out, 0, 10);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            Assert.That(rig.Slice(Out, 10), Is.EqualTo(Fill(0x55, 10)), "reads work");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x10));
            Assert.That(sense[1], Is.EqualTo(0x02));
        }

        [Test]
        public void System_reset_drops_a_saved_seek()
        {
            // GA26-1661-9 page 4-6: started only when the chain ends normally.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            rig.Disk.Select(S370DasdCommand.Seek);
            rig.Disk.Execute(S370DasdCommand.Seek, new BytesOut(0, 0, 0, 1, 0, 2), out _);
            rig.Disk.SystemReset();
            rig.Disk.ChainEnded();
            rig.Tick(100_000_000);
            Assert.That(rig.Disk.Cylinder, Is.EqualTo(0), "a chain end would have started it");
        }

        [TestCase("3380", 100, 0)]
        [TestCase("3350", 100, 96)]
        [TestCase("3350", 1, 125)]
        public void Read_sector_after_set_sector(string model, int set, int expected)
        {
            using var rig = new DasdTestRig(model == "3380" ? S370DasdProfile.Ibm3380() : S370DasdProfile.Ibm3350On3830Model2(), model, 2);
            rig.Bytes(0x500, (byte)set);
            rig.Ccw(0x100, S370DasdCommand.SetSector, 0x500, DasdTestRig.CC, 1);
            rig.Ccw(0x108, S370DasdCommand.ReadSector, Out, 0, 1);
            rig.Memory[Out] = 0xEE;
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That((int)rig.Memory[Out], Is.EqualTo(expected));
        }

        [Test]
        public void Read_after_space_count_with_wrong_lengths_is_a_data_check()
        {
            // Memorex 3890-2 page 3-26.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 2);
            rig.WriteTrack(1, 2, (Array.Empty<byte>(), Fill(1, 10)), (Array.Empty<byte>(), Fill(0x77, 20)));
            Position(rig, 1, 2, 1);
            rig.Bytes(0x520, 0x00, 0x00, 0x08);
            rig.Ccw(0x118, S370DasdCommand.SpaceCount, 0x520, DasdTestRig.CC, 3);
            rig.Ccw(0x120, S370DasdCommand.ReadData, Out, 0, 20);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDeUc));
            Assert.That((int)(csw & 0xFFFF), Is.EqualTo(12), "the eight bytes asked for moved");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x08));
            Assert.That(sense[7], Is.EqualTo(0x43));
        }

        [Test]
        public void Overflow_into_a_track_without_record_1_is_no_record_found_and_operation_incomplete()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            rig.WriteTrack(1, 2, (Array.Empty<byte>(), Fill(1, 10)));
            rig.WriteTrack(1, 3);
            byte[] track = rig.Image.ReadTrack(1, 2);
            Assert.That(CkdTrack.TryGetRecordAt(track, 1, out CkdRecord r), Is.True);
            track[r.CountOffset] |= 0x80;
            rig.Image.WriteTrack(1, 2, track);
            Position(rig, 1, 2, 1);
            rig.Ccw(0x118, S370DasdCommand.ReadData, Out, 0, 20);
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            Assert.That(Sense(rig, 24)[1], Is.EqualTo(0x09), "bit 4 no record found, bit 7 operation incomplete");
        }

        [Test]
        public void Write_home_address_leaves_only_the_home_address_and_record_0_may_follow()
        {
            // GA26-1592-5 page 54.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 2);
            rig.WriteTrack(1, 2, (Array.Empty<byte>(), Fill(1, 10)));
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 2);
            rig.Bytes(0x508, 0xC0);
            rig.Bytes(0x510, 0, 0, 1, 0, 2);
            rig.Bytes(0x600, 0, 1, 0, 2, 0, 0, 0, 8, 1, 2, 3, 4, 5, 6, 7, 8);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.WriteHomeAddress, 0x510, 0, 5);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(CkdTrack.CountRecords(rig.Image.ReadTrack(1, 2)), Is.EqualTo(0));

            rig.Tick(50_000_000);
            while (rig.TakeMountInterruption() >= 0) { }

            rig.Ccw(0x110, S370DasdCommand.WriteHomeAddress, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x118, S370DasdCommand.WriteRecord0, 0x600, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(CkdTrack.CountRecords(rig.Image.ReadTrack(1, 2)), Is.EqualTo(1));
        }

        [TestCase(0x02, 2, TestName = "a defective track flag")]
        [TestCase(0x00, 3, TestName = "another head")]
        public void Write_home_address_the_image_cannot_hold_is_invalid_argument(int flag, int head)
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 2);
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 2);
            rig.Bytes(0x508, 0xC0);
            rig.Bytes(0x510, (byte)flag, 0, 1, 0, (byte)head);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.WriteHomeAddress, 0x510, 0, 5);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDeUc));
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x80));
            Assert.That(sense[7] & 0x0F, Is.EqualTo(4));
        }

        [Test]
        public void Read_special_home_address_needs_diagnostic_authorization()
        {
            // Memorex pages 3-77 to 3-79.
            using DasdTestRig rig = Rig3390();
            rig.Bytes(0x500, 0, 0, 0, 1, 0, 2);
            rig.Bytes(0x508, 0xC4);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.ReadSpecialHomeAddress, Out, 0, 28);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            byte[] expected = new byte[28];
            expected[21] = 1;
            expected[23] = 2;
            Assert.That(rig.Slice(Out, 28), Is.EqualTo(expected));

            rig.Bytes(0x508, 0xC0);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDeUc));
            Assert.That(Sense(rig, 32)[7], Is.EqualTo(5));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Diagnostic_control_inhibits_and_enables_writes(bool ibm3990)
        {
            // GA26-1661-9 pages 4-91 to 4-93; SVA reference pages 48-56.
            using DasdTestRig rig = ibm3990 ? Rig3390() : new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.WriteTrack(1, 2, (Array.Empty<byte>(), Fill(1, 10)));
            rig.Bytes(0x508, 0x04);
            rig.Bytes(0x530, 0x02, 0x40, 0, 0);
            rig.Ccw(0x200, S370DasdCommand.SetFileMask, 0x508, DasdTestRig.CC, 1);
            rig.Ccw(0x208, S370DasdCommand.DiagnosticControl, 0x530, 0, 4);
            Assert.That(Status(rig.Run(0x200)), Is.EqualTo(CeDe));
            Position(rig, 1, 2, 1);
            rig.Ccw(0x118, S370DasdCommand.WriteData, 0x700, 0, 10);
            rig.Bytes(0x700, Fill(9, 10));
            Assert.That(Status(rig.Run(0x100)) & Uc, Is.EqualTo(Uc));
            byte[] sense = Sense(rig, ibm3990 ? 32 : 24);
            Assert.That(sense[0], Is.EqualTo(0x10));
            Assert.That(sense[1], Is.EqualTo(0x02));

            rig.Bytes(0x530, 0x08, 0x00, 0, 0);
            Assert.That(Status(rig.Run(0x200)), Is.EqualTo(CeDe));
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe), "writes again");
            Assert.That(Data(rig, 1, 2, 1), Is.EqualTo(Fill(9, 10)));
        }

        [Test]
        public void Diagnostic_control_without_the_file_mask_is_not_permitted()
        {
            using DasdTestRig rig = Rig3390();
            rig.Bytes(0x530, 0x02, 0x40, 0, 0);
            rig.Ccw(0x200, S370DasdCommand.DiagnosticControl, 0x530, 0, 4);
            Assert.That(Status(rig.Run(0x200)), Is.EqualTo(CeDeUc));
            Assert.That(Sense(rig, 32)[7], Is.EqualTo(5));
        }

        [TestCase(0x53)]
        [TestCase(0x73)]
        [TestCase(0x44)]
        public void Diagnostic_test_commands_are_command_reject(int code)
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 2);
            rig.Ccw(0x100, (byte)code, Out, DasdTestRig.SLI, 1);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc));
            Assert.That(Sense(rig, 24)[0], Is.EqualTo(0x80));
        }

        [Test]
        public void Reset_allegiance_reports_the_reservation()
        {
            // Memorex page 3-45, SVA reference pages 71-73.
            using DasdTestRig rig = Rig3390();
            rig.Ccw(0x100, S370DasdCommand.DeviceReserve, Out, 0, 32);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            rig.Ccw(0x100, S370DasdCommand.ResetAllegiance, Out, 0, 32);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            byte[] expected = new byte[32];
            expected[0] = 0xA0;
            expected[1] = 0x20;
            Assert.That(rig.Slice(Out, 32), Is.EqualTo(expected));
        }

        [Test]
        public void Sense_subsystem_status_reports_the_cache_disabled_for_maintenance()
        {
            // SVA reference pages 100-106.
            using DasdTestRig rig = Rig3390();
            rig.Ccw(0x100, S370DasdCommand.SenseSubsystemStatus, Out, 0, 40);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Memory[Out + 4], Is.EqualTo(0x20));
            Assert.That(rig.Memory[Out + 5], Is.EqualTo(0x10));

            rig.Bytes(0x500, 0x40, 0x00);
            rig.Ccw(0x100, S370DasdCommand.SetSubsystemMode, 0x500, 0, 2);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDeUc), "activate cache");
            Assert.That(Sense(rig, 32)[7], Is.EqualTo(0x0F));
        }

        [Test]
        public void Read_configuration_data_has_the_four_node_descriptors()
        {
            // SVA reference Tables 2-29 to 2-33.
            using DasdTestRig rig = Rig3390();
            rig.Ccw(0x100, S370DasdCommand.ReadConfigurationData, Out, 0, 256);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(Out, 13), Is.EqualTo(new byte[] { 0xCC, 0x01, 0x01, 0x00, 0x40, 0x40, 0xF3, 0xF3, 0xF9, 0xF0, 0xC1, 0xF1, 0xF8 }), "3390 A18");
            Assert.That(rig.Memory[Out + 64], Is.EqualTo(0xD4));
            Assert.That(rig.Memory[Out + 96], Is.EqualTo(0xF0));
            Assert.That(rig.Memory[Out + 224], Is.EqualTo(0x80));
        }

        [Test]
        public void Buffered_log_of_a_3380_counts_access_moves_and_bytes()
        {
            // GA26-1661-9 page 12-30.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 3);
            rig.WriteTrack(2, 2, (Array.Empty<byte>(), Fill(1, 10)));
            Position(rig, 2, 2, 1);
            rig.Ccw(0x118, S370DasdCommand.ReadData, Out, 0, 10);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe), "no access move this time");
            rig.Ccw(0x200, S370DasdCommand.ReadAndResetBufferedLog, 0x800, 0, 24);
            Assert.That(Status(rig.Run(0x200)), Is.EqualTo(CeDe));
            Assert.That(rig.Memory[0x802], Is.EqualTo(0x10));
            Assert.That(rig.Memory[0x807], Is.EqualTo(0x68));
            Assert.That(rig.Memory[0x80B], Is.EqualTo(20));
            Assert.That(rig.Memory[0x811], Is.EqualTo(1));
        }

        [Test]
        public void Buffered_log_of_a_3390_is_exception_class_6()
        {
            // SVA reference pages 182-194.
            using DasdTestRig rig = Rig3390();
            rig.WriteTrack(2, 2, (Array.Empty<byte>(), Fill(1, 10)));
            Position(rig, 2, 2, 1);
            rig.Ccw(0x118, S370DasdCommand.ReadData, Out, 0, 10);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            rig.Ccw(0x200, S370DasdCommand.ReadAndResetBufferedLog, 0x800, 0, 32);
            Assert.That(Status(rig.Run(0x200)), Is.EqualTo(CeDe));
            byte[] expected = new byte[32];
            expected[2] = 0x06;
            expected[5] = 0x26;
            expected[6] = 0x41;
            expected[9] = 1;
            expected[22] = 0x60;
            expected[26] = 0x02;
            expected[31] = 10;
            Assert.That(rig.Slice(0x800, 32), Is.EqualTo(expected));
        }

        [Test]
        public void A_full_seek_counter_gives_unit_check_and_sense_resets_it()
        {
            // GA26-1592-5 page 73.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 2);
            rig.Bytes(0x500, 0, 0, 0, 0, 0, 2);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            for (int i = 0; i < 0x8000; i++)
            {
                Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            }

            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc));
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[2], Is.EqualTo(0x10));
            Assert.That(sense[7], Is.EqualTo(0x60));
            Assert.That(sense[16], Is.EqualTo(0x80));
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe), "counted from zero again");
        }

        [Test]
        public void Unconditional_reserve_on_a_single_channel_3830_2_is_command_reject()
        {
            // GA26-1617-5 page 51.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350On3830Model2(), "3350", 2);
            rig.Ccw(0x100, S370DasdCommand.UnconditionalReserve, Out, 0, 24);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc));
            Assert.That(Sense(rig, 24)[0], Is.EqualTo(0x80));
        }

        [Test]
        public void Write_ckd_next_track_past_the_extent_is_file_protected_on_a_3880()
        {
            // GA26-1661-9 page 12-4; the Define Extent mask has bit 5 set (page 4-24).
            S370DasdProfile p = S370DasdProfile.Ibm3380();
            p.SpeedMatchingBuffer = true;
            using var rig = new DasdTestRig(p, "3380", 3);
            rig.WriteTrack(1, 3);
            rig.WriteTrack(1, 4, (Array.Empty<byte>(), Fill(0xEE, 16)));
            rig.Bytes(0x500, 0xC4, 0xC0, 0, 8, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 3);
            rig.Bytes(0x520, 0x03, 0, 0, 2, 0, 1, 0, 3, 0, 1, 0, 3, 0, 0, 0, 0);
            rig.Bytes(0x600, 0, 1, 0, 3, 1, 0, 0, 8);
            rig.Bytes(0x700, 0, 1, 0, 4, 1, 0, 0, 8);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.WriteCkd, 0x600, DasdTestRig.CC, 16);
            rig.Ccw(0x118, S370DasdCommand.WriteCkdNextTrack, 0x700, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDeUc));
            Assert.That(Sense(rig, 24)[1], Is.EqualTo(0x04));
            Assert.That(Data(rig, 1, 4, 1), Is.EqualTo(Fill(0xEE, 16)));
        }

        private static DasdTestRig Rig3390() => new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", 1113, CkdImageFormat.Compressed);

        /// <summary>Seek, Search ID Equal and TIC at 0x100-0x117; the next CCW is at 0x118.</summary>
        private static void Position(DasdTestRig rig, int cylinder, int head, int record)
        {
            rig.Bytes(0x500, 0, 0, 0, (byte)cylinder, 0, (byte)head);
            rig.Bytes(0x510, 0, (byte)cylinder, 0, (byte)head, (byte)record);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
        }

        private static CkdImage OpenReadOnly(DasdTestRig rig)
        {
            string path = rig.Image.Path;
            rig.Disk.Unmount();
            rig.Image.Dispose();
            CkdImage image = CkdImage.Open(path, false);
            rig.Disk.Mount(image);
            rig.TakeMountInterruption();
            return image;
        }

        private static byte[] Data(DasdTestRig rig, int cylinder, int head, int record)
        {
            Assert.That(rig.Image.TryReadRecord(cylinder, head, (byte)record, out _, out _, out byte[] data), Is.True, "record " + record);
            return data;
        }

        private static byte[] Sense(DasdTestRig rig, int count)
        {
            rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, DasdTestRig.SLI, (ushort)count);
            Assert.That(Status(rig.Run(0x300)), Is.EqualTo(CeDe));
            return rig.Slice(0x900, count);
        }

        private static int Status(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static byte[] Fill(byte value, int n)
        {
            byte[] b = new byte[n];
            Array.Fill(b, value);
            return b;
        }

        /// <summary>The channel's side of a control command: the bytes in storage.</summary>
        private sealed class BytesOut : IS370DataPath
        {
            private readonly byte[] _bytes;
            private int _next;

            public BytesOut(params byte[] bytes) => _bytes = bytes;

            /// <inheritdoc/>
            public bool TryTakeByte(out byte value)
            {
                value = _next < _bytes.Length ? _bytes[_next] : (byte)0;
                return _next++ < _bytes.Length;
            }

            /// <inheritdoc/>
            public bool TryPutByte(byte value) => false;
        }
    }
}
