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
    /// The 3880 extra commands (GA26-1661-9 chapter 4) and the 3990 path control commands (SVA
    /// reference MP4005C pages 67-78), through the real <see cref="S370ChannelSubsystem"/>.
    /// </summary>
    [TestFixture]
    public sealed class S370Dasd3880ExtendedTests
    {
        private const byte CeDe = 0x0C;
        private const byte Uc = 0x02;

        [Test]
        public void Read_device_characteristics_with_the_extended_attachment_is_figure_4_4()
        {
            S370DasdProfile p = S370DasdProfile.Ibm3380();
            p.ExtendedAttachment = true;
            using var rig = new DasdTestRig(p, "3380", 2);
            byte[] rdc = Run(rig, S370DasdCommand.ReadDeviceCharacteristics, 64);
            byte[] expected = new byte[64];
            byte[] head =
            {
                0x38, 0x80, 0x03, 0x33, 0x80, 0x02, 0x00, 0x00, 0x00, 0x00, 0x20, 0x0E, 0x03, 0x75, 0x00, 0x0F,
                0xDE, 0x00, 0xBB, 0x60, 0x04, 0x40, 0x01, 0x20, 0x01, 0xEC, 0x00, 0xEC, 0x03, 0x75, 0x00, 0x0F,
                0x03, 0x76, 0x00, 0x0F, 0xFF, 0xFD, 0x00, 0x0F, 0x14, 0x0E,
            };
            Array.Copy(head, expected, head.Length);
            Assert.That(rdc, Is.EqualTo(expected), "GA26-1661-9 Figure 4-4, column 3380 A04 AA4/B04");
        }

        [Test]
        public void Read_device_characteristics_with_the_speed_matching_buffer_gives_model_C3()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 2);
            byte[] rdc = Run(rig, S370DasdCommand.ReadDeviceCharacteristics, 64);
            Assert.That(rdc[2], Is.EqualTo(0xC3), "Figure 4-4 byte 2 'With SMB'");
        }

        [Test]
        public void Invalid_command_on_a_3380_is_message_0()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.Ccw(0x100, 0x2B, 0x600, 0, 1);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc));
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x80));
            Assert.That(sense[7], Is.EqualTo(0x00), "page 12-12: message 0, an invalid command");
        }

        [Test]
        public void Path_group_commands_without_dynamic_path_selection_are_command_reject()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.Ccw(0x100, S370DasdCommand.SensePathGroupId, 0x600, 0, 12);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc), "page 12-1");
            Assert.That(Sense(rig, 24)[0], Is.EqualTo(0x80));
        }

        [Test]
        public void Set_then_sense_path_group_id_gives_the_id_not_grouped()
        {
            using var rig = new DasdTestRig(Dps(), "3380", 2);
            Assert.That(Run(rig, S370DasdCommand.SensePathGroupId, 12), Is.EqualTo(new byte[12]), "page 4-61: 00, no ID since reset");

            rig.Bytes(0x500, 0x80, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
            rig.Ccw(0x100, S370DasdCommand.SetPathGroupId, 0x500, 0, 12);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));

            byte[] id = Run(rig, S370DasdCommand.SensePathGroupId, 12);
            Assert.That(id, Is.EqualTo(new byte[] { 0x88, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }), "10 = valid ID not grouped, bit 4 multipath");

            // Page 4-22: another ID on the same channel is rejected.
            rig.Bytes(0x500, 0x80, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9);
            rig.Ccw(0x100, S370DasdCommand.SetPathGroupId, 0x500, 0, 12);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe | Uc));
            Assert.That(Sense(rig, 24)[0], Is.EqualTo(0x80));

            // Page 4-22: a system reset resets the path group ID.
            rig.Disk.SystemReset();
            Assert.That(Run(rig, S370DasdCommand.SensePathGroupId, 12)[0], Is.EqualTo(0x00));
        }

        [Test]
        public void Set_path_group_id_must_be_the_only_command_in_the_chain()
        {
            using var rig = new DasdTestRig(Dps(), "3380", 2);
            rig.Bytes(0x500, 0x00, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
            rig.Ccw(0x100, S370DasdCommand.NoOperation, 0, DasdTestRig.CC | DasdTestRig.SLI, 1);
            rig.Ccw(0x108, S370DasdCommand.SetPathGroupId, 0x500, 0, 12);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc), "page 4-20");
            Assert.That(Sense(rig, 24)[7], Is.EqualTo(0x02));
        }

        [Test]
        public void Reserve_shows_in_sense_path_group_id_and_release_ends_it()
        {
            using var rig = new DasdTestRig(Dps(), "3380", 2);
            rig.Ccw(0x100, S370DasdCommand.DeviceReserve, 0x700, DasdTestRig.SLI, 24);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe), "page 4-65");
            Assert.That((int)(csw & 0xFFFF), Is.EqualTo(0), "24 sense bytes");
            Assert.That(Run(rig, S370DasdCommand.SensePathGroupId, 12)[0], Is.EqualTo(0x30), "bits 2-3 = 11 reserved to this channel");
            rig.Ccw(0x100, S370DasdCommand.DeviceRelease, 0x700, DasdTestRig.SLI, 24);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(Run(rig, S370DasdCommand.SensePathGroupId, 12)[0], Is.EqualTo(0x00));
        }

        [Test]
        public void Unconditional_reserve_not_first_in_the_chain_ends_with_unit_check()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 2);
            rig.Ccw(0x100, S370DasdCommand.NoOperation, 0, DasdTestRig.CC | DasdTestRig.SLI, 1);
            rig.Ccw(0x108, S370DasdCommand.UnconditionalReserve, 0x700, DasdTestRig.SLI, 24);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe | Uc), "page 4-66: channel end, device end and unit check");
            rig.Ccw(0x100, S370DasdCommand.UnconditionalReserve, 0x700, DasdTestRig.SLI, 24);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe), "first in the chain");
        }

        [Test]
        public void Suspend_multipath_reconnection_ends_with_channel_end_and_device_end()
        {
            using var rig = new DasdTestRig(Dps(), "3380", 2);
            rig.Ccw(0x100, S370DasdCommand.SuspendMultipathReconnection, 0, DasdTestRig.SLI, 1);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe), "page 4-19");
        }

        [Test]
        public void Define_extent_without_the_speed_matching_buffer_is_command_reject()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            Extent(rig, 0x500, 0xC0, 0, 0, 0, 0);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc), "page 4-23");
        }

        [Test]
        public void A_seek_outside_the_extent_is_file_protected()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14);
            rig.Bytes(0x520, 0, 0, 0, 2, 0, 0);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.Seek, 0x520, 0, 6);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe | Uc));
            Assert.That(Sense(rig, 24)[1], Is.EqualTo(0x04), "page 12-4 byte 1 bit 5");
        }

        [Test]
        public void Define_extent_with_byte_1_not_11_is_invalid_argument()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            Extent(rig, 0x500, 0x40, 0, 0, 1, 14);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe | Uc), "page 4-25: bits 0 and 1 must be on");
            byte[] sense = Sense(rig, 24);
            Assert.That(sense[0], Is.EqualTo(0x80));
            Assert.That(sense[7], Is.EqualTo(0x04));
        }

        [Test]
        public void Define_extent_after_set_file_mask_is_invalid_sequence()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.Bytes(0x520, 0xC0);
            Extent(rig, 0x500, 0xC0, 0, 0, 1, 14);
            rig.Ccw(0x100, S370DasdCommand.SetFileMask, 0x520, DasdTestRig.CC, 1);
            rig.Ccw(0x108, S370DasdCommand.DefineExtent, 0x500, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc));
            Assert.That(Sense(rig, 24)[7], Is.EqualTo(0x02));
        }

        [Test]
        public void Locate_record_read_data_reads_two_records_across_a_track()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3, (Array.Empty<byte>(), Fill(0xA1, 16)), (Array.Empty<byte>(), Fill(0xA2, 16)));
            rig.WriteTrack(1, 4, (Array.Empty<byte>(), Fill(0xB1, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14);

            // Locate Record, Read Data, count 2, search CCHHR 0001 0003 02.
            Locate(rig, 0x520, 0x06, 2, 1, 3, 2, 0);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.ReadData, 0x600, DasdTestRig.CC, 16);
            rig.Ccw(0x118, S370DasdCommand.ReadData, 0x700, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(0x600, 16), Is.EqualTo(Fill(0xA2, 16)), "the record the search found");
            Assert.That(rig.Slice(0x700, 16), Is.EqualTo(Fill(0xB1, 16)), "head switch in the domain, R0 passed over (page 4-25)");
        }

        [Test]
        public void Locate_record_search_not_found_is_no_record_found()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3, (Array.Empty<byte>(), Fill(0xA1, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x520, 0x06, 1, 1, 3, 7, 0);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.ReadData, 0x600, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe | Uc));
            Assert.That(Sense(rig, 24)[1], Is.EqualTo(0x08), "page 12-4 byte 1 bit 4");
        }

        [Test]
        public void A_command_that_does_not_conform_to_the_domain_is_rejected()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3, (Array.Empty<byte>(), Fill(0xA1, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14);
            Locate(rig, 0x520, 0x06, 1, 1, 3, 1, 0);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.ReadMultipleCkd, 0x600, 0, 64);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc), "page 4-29: Read Multiple CKD is not permitted");
            Assert.That(Sense(rig, 24)[0], Is.EqualTo(0x80), "page 12-1");
        }

        [Test]
        public void Locate_record_write_data_with_two_write_update_data_updates_both_records()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3, (Array.Empty<byte>(), Fill(0xA1, 16)), (Array.Empty<byte>(), Fill(0xA2, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14, 16);
            Locate(rig, 0x520, 0x01, 2, 1, 3, 1, 0);
            rig.Bytes(0x600, Fill(0x51, 16));
            rig.Bytes(0x700, Fill(0x52, 16));
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.WriteUpdateData, 0x600, DasdTestRig.CC, 16);
            rig.Ccw(0x118, S370DasdCommand.WriteUpdateData, 0x700, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(Data(rig, 1, 3, 1), Is.EqualTo(Fill(0x51, 16)));
            Assert.That(Data(rig, 1, 3, 2), Is.EqualTo(Fill(0x52, 16)));
        }

        [Test]
        public void An_update_write_with_the_wrong_block_size_is_intent_violation()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3, (Array.Empty<byte>(), Fill(0xA1, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14, 20);
            Locate(rig, 0x520, 0x01, 1, 1, 3, 1, 0);
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.WriteData, 0x600, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe | Uc));
            Assert.That(Sense(rig, 24)[2], Is.EqualTo(0x08), "page 12-5 byte 2 bit 4");
        }

        [Test]
        public void Locate_record_format_write_then_write_ckd_next_track_formats_two_tracks()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3);
            rig.WriteTrack(1, 4, (Array.Empty<byte>(), Fill(0xEE, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14, 8);

            // Format Write, count 2, search R0 of 0001 0003.
            Locate(rig, 0x520, 0x03, 2, 1, 3, 0, 0);
            rig.Bytes(0x600, 0, 1, 0, 3, 1, 0, 0, 8);
            rig.Bytes(0x608, Fill(0x61, 8));
            rig.Bytes(0x700, 0, 1, 0, 4, 1, 0, 0, 8);
            rig.Bytes(0x708, Fill(0x62, 8));
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.WriteCkd, 0x600, DasdTestRig.CC, 16);
            rig.Ccw(0x118, S370DasdCommand.WriteCkdNextTrack, 0x700, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(CkdTrack.CountRecords(rig.Image.ReadTrack(1, 3)), Is.EqualTo(2));
            Assert.That(Data(rig, 1, 3, 1), Is.EqualTo(Fill(0x61, 8)));
            Assert.That(CkdTrack.CountRecords(rig.Image.ReadTrack(1, 4)), Is.EqualTo(2), "page 4-87: R0 kept, the old R1 gone");
            Assert.That(Data(rig, 1, 4, 1), Is.EqualTo(Fill(0x62, 8)));
        }

        [Test]
        public void Locate_record_write_track_updates_r0_and_erases_the_rest()
        {
            using var rig = new DasdTestRig(Smb(), "3380", 3);
            rig.WriteTrack(1, 3, (Array.Empty<byte>(), Fill(0xA1, 16)));
            Extent(rig, 0x500, 0xC0, 1, 0, 1, 14, 8);

            // Page 4-30: Locate Record (Write Track, count 2), Write Data (count 8), Erase (count 8).
            Locate(rig, 0x520, 0x0B, 2, 1, 3, 0, 0);
            rig.Bytes(0x600, Fill(0x77, 8));
            rig.Ccw(0x100, S370DasdCommand.DefineExtent, 0x500, DasdTestRig.CC, 16);
            rig.Ccw(0x108, S370DasdCommand.LocateRecord, 0x520, DasdTestRig.CC, 16);
            rig.Ccw(0x110, S370DasdCommand.WriteData, 0x600, DasdTestRig.CC, 8);
            rig.Ccw(0x118, S370DasdCommand.Erase, 0x700, 0, 8);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(CkdTrack.CountRecords(rig.Image.ReadTrack(1, 3)), Is.EqualTo(1), "only R0 is left");
            Assert.That(Data(rig, 1, 3, 0), Is.EqualTo(Fill(0x77, 8)));
        }

        [Test]
        public void On_a_3990_reserve_gives_32_sense_bytes_and_must_come_first()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", 1113, CkdImageFormat.Compressed);
            rig.Ccw(0x100, S370DasdCommand.DeviceReserve, 0x700, DasdTestRig.SLI, 32);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe), "SVA reference page 67");
            Assert.That((int)(csw & 0xFFFF), Is.EqualTo(0), "32 bytes");
            rig.Ccw(0x100, S370DasdCommand.NoOperation, 0, DasdTestRig.CC | DasdTestRig.SLI, 1);
            rig.Ccw(0x108, S370DasdCommand.UnconditionalReserve, 0x700, DasdTestRig.SLI, 32);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(Uc), "page 70: preceded by another command");
            Assert.That(Sense(rig, 32)[7], Is.EqualTo(0x02));
        }

        [Test]
        public void On_a_3990_sense_path_group_id_may_follow_suspend_multipath_reconnection()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", 1113, CkdImageFormat.Compressed);
            rig.Ccw(0x100, S370DasdCommand.SuspendMultipathReconnection, 0, DasdTestRig.CC | DasdTestRig.SLI, 1);
            rig.Ccw(0x108, S370DasdCommand.SensePathGroupId, 0x600, 0, 12);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe), "SVA reference page 76");
        }

        [Test]
        public void On_a_3990_space_count_past_the_last_record_gives_invalid_track_format_on_read_data()
        {
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3390(), "3390", 1113, CkdImageFormat.Compressed);
            rig.WriteTrack(2, 1, (Array.Empty<byte>(), Fill(0xA1, 16)));
            rig.Bytes(0x500, 0, 0, 0, 2, 0, 1);
            rig.Bytes(0x510, 0, 2, 0, 1, 1);
            rig.Bytes(0x520, 0, 0, 16);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            rig.Ccw(0x118, S370DasdCommand.SpaceCount, 0x520, DasdTestRig.CC, 3);
            rig.Ccw(0x120, S370DasdCommand.ReadData, 0x600, 0, 16);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe | Uc), "SVA reference page 236");
            Assert.That((uint)(csw >> 32) & 0xFFFFFF, Is.EqualTo(0x128u), "the unit check is on the Read Data");
            Assert.That(Sense(rig, 32)[1], Is.EqualTo(0x40), "invalid track format");
        }

        [Test]
        public void Seek_head_after_a_saved_3880_seek_keeps_the_cylinder_and_takes_its_head()
        {
            // The MVS paging chain from the TK5 boot: Seek cyl 2 head 0, Set File Mask, Seek Head
            // cyl 2 head 1, Search ID Equal on cyl 2 head 1 record 1, TIC, Write Data.
            // GA26-1661-9 pages 4-6 and 4-9.
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3350(), "3350", 3);
            rig.WriteTrack(2, 1, (Array.Empty<byte>(), Fill(0xA1, 16)));
            rig.Bytes(0x500, 0, 0, 0, 2, 0, 0);
            rig.Bytes(0x506, 0x88);
            rig.Bytes(0x510, 0, 0, 0, 2, 0, 1);
            rig.Bytes(0x518, 0, 2, 0, 1, 1);
            rig.Bytes(0x600, Fill(0x5A, 16));
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC | DasdTestRig.SLI, 6);
            rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            rig.Ccw(0x110, S370DasdCommand.SeekHead, 0x510, DasdTestRig.CC, 6);
            rig.Ccw(0x118, S370DasdCommand.SearchIdEqual, 0x518, DasdTestRig.CC, 5);
            rig.Ccw(0x120, DasdTestRig.TIC, 0x118, 0, 0);
            rig.Ccw(0x128, S370DasdCommand.WriteData, 0x600, 0, 16);
            Assert.That(Status(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Disk.Cylinder, Is.EqualTo(2));
            Assert.That(Data(rig, 2, 1, 1), Is.EqualTo(Fill(0x5A, 16)));
        }

        private static S370DasdProfile Smb()
        {
            S370DasdProfile p = S370DasdProfile.Ibm3380();
            p.SpeedMatchingBuffer = true;
            return p;
        }

        private static S370DasdProfile Dps()
        {
            S370DasdProfile p = S370DasdProfile.Ibm3380();
            p.DynamicPathSelection = true;
            return p;
        }

        private static void Extent(DasdTestRig rig, uint at, byte global, int bc, int bh, int ec, int eh, int blockSize = 0)
        {
            rig.Bytes(at, 0xC0, global, (byte)(blockSize >> 8), (byte)blockSize, 0, 0, 0, 0,
                (byte)(bc >> 8), (byte)bc, (byte)(bh >> 8), (byte)bh, (byte)(ec >> 8), (byte)ec, (byte)(eh >> 8), (byte)eh);
        }

        private static void Locate(DasdTestRig rig, uint at, byte op, int count, int cylinder, int head, int record, int sector)
        {
            rig.Bytes(at, op, 0, 0, (byte)count, (byte)(cylinder >> 8), (byte)cylinder, (byte)(head >> 8), (byte)head,
                (byte)(cylinder >> 8), (byte)cylinder, (byte)(head >> 8), (byte)head, (byte)record, (byte)sector, 0, 0);
        }

        private static byte[] Fill(byte value, int n)
        {
            byte[] b = new byte[n];
            b.AsSpan().Fill(value);
            return b;
        }

        private static byte[] Data(DasdTestRig rig, int cylinder, int head, int record)
        {
            Assert.That(rig.Image.TryReadRecord(cylinder, head, (byte)record, out _, out _, out byte[] data), Is.True, "record " + record);
            return data;
        }

        private static int Status(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static byte[] Run(DasdTestRig rig, byte command, int count)
        {
            rig.Ccw(0x100, command, 0x600, DasdTestRig.SLI, (ushort)count);
            ulong csw = rig.Run(0x100);
            Assert.That(Status(csw), Is.EqualTo(CeDe));
            return rig.Slice(0x600, count);
        }

        private static byte[] Sense(DasdTestRig rig, int count)
        {
            rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, DasdTestRig.SLI, (ushort)count);
            Assert.That(Status(rig.Run(0x300)), Is.EqualTo(CeDe));
            return rig.Slice(0x900, count);
        }
    }
}
