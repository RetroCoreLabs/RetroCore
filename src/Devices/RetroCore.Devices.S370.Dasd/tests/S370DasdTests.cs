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
    /// Channel programs through the real <see cref="S370ChannelSubsystem"/> against a small
    /// 3330 image (GA26-1592-5 "Channel Commands" and "Channel Programs").
    /// </summary>
    [TestFixture]
    public sealed class S370DasdTests
    {
        private const byte CeDe = 0x0C;
        private DasdTestRig _rig = null!;

        [SetUp]
        public void SetUp()
        {
            _rig = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 3);

            // Cylinder 1 head 2: R1 "AAAA..." no key, R2 key "K2" data "BBB...", R3 data "CCC...".
            _rig.WriteTrack(1, 2,
                (Array.Empty<byte>(), Fill(0xA1, 16)),
                (new byte[] { 0xD2, 0xF2 }, Fill(0xB2, 20)),
                (Array.Empty<byte>(), Fill(0xC3, 12)));
        }

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void A_system_reset_drops_the_device_end_from_a_mount_and_the_chain_state()
        {
            // GA26-1592-5 page 74 (3830): a system reset "resets all reservations and status
            // conditions stored in the storage control for the channel ... and resets all
            // device interrupts". A drive with no channel attached keeps the mount status
            // pending, so it can be looked at directly.
            S370Dasd drive = new S370Dasd(S370DasdProfile.Ibm3330(), () => 0);
            drive.Mount(_rig.Image);
            Assert.That(drive.PendingStatus, Is.Not.EqualTo(S370UnitStatus.None), "the mount raised status");

            drive.SystemReset();

            Assert.That(drive.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Assert.That(drive.FileMask, Is.EqualTo((byte)0));
        }

        [Test]
        public void IO_system_reset_reaches_the_drive_and_clears_its_queued_interruption()
        {
            _rig.Disk.Unmount();
            _rig.Disk.Mount(_rig.Image);
            _rig.Channels.IoSystemReset();
            Assert.That(_rig.Channels.TryTakeInterruption(0xFFFFFFFFu, out _, out _), Is.False, "GA22-7000-4 page 195: interruption conditions reset");
            Assert.That(_rig.Disk.PendingStatus, Is.EqualTo(S370UnitStatus.None));
        }

        [Test]
        public void Seek_SearchIdEqual_TicLoop_ReadData_reads_the_record()
        {
            // GA26-1592-5 page 65 "Read Insurance Policy Number": Seek, Search ID Equal, TIC *-8, Read Data.
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x03);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            _rig.Ccw(0x118, S370DasdCommand.ReadData, 0x600, 0, 12);

            ulong csw = _rig.Run(0x100);

            Assert.That(UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That(ChannelStatus(csw), Is.EqualTo(0));
            Assert.That(csw & 0xFFFF, Is.EqualTo(0ul), "residual count");
            Assert.That(_rig.Slice(0x600, 12), Is.EqualTo(Fill(0xC3, 12)), "R3 data");
            Assert.That(_rig.Disk.Cylinder, Is.EqualTo(1));
        }

        [Test]
        public void Search_steps_record_by_record_so_the_read_ends_after_R3_passes_the_head()
        {
            // Rotation: the program ends no earlier than the seek (10 ms, page 3) plus the time
            // until record 3's data has passed (page 70 layout: R3 starts at 237 + 151 + 157 cells
            // of 13440 per 16.7 ms).
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x03);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            _rig.Ccw(0x118, S370DasdCommand.ReadData, 0x600, 0, 12);
            _rig.Run(0x100);
            long r3DataEnd = (237 + (135 + 16) + (191 + 2 + 20) + 135 + 12) * 16_700_000L / 13440;
            Assert.That(_rig.Now, Is.GreaterThanOrEqualTo(10_000_000 + r3DataEnd - 16_700_000).And.LessThan(10_000_000 + r3DataEnd + 16_700_000 + 20_000));
        }

        [Test]
        public void Instant_timing_runs_seek_search_read_in_no_machine_time_with_the_real_status_and_data()
        {
            // disk-speed instant: the same chain as Seek_SearchIdEqual_TicLoop_ReadData, the same
            // CSW and data as real timing, but no seek, rotation or transfer time passes.
            using var real = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 3);
            using var instant = new DasdTestRig(S370DasdProfile.Ibm3330(), "3330", 3);
            instant.Disk.InstantTiming = true;
            DasdTestRig[] rigs = { real, instant };
            ulong[] csws = new ulong[2];
            for (int i = 0; i < 2; i++)
            {
                DasdTestRig r = rigs[i];
                r.WriteTrack(1, 2,
                    (Array.Empty<byte>(), Fill(0xA1, 16)),
                    (new byte[] { 0xD2, 0xF2 }, Fill(0xB2, 20)),
                    (Array.Empty<byte>(), Fill(0xC3, 12)));
                r.Bytes(0x500, 0, 0, 0, 1, 0, 2);
                r.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x03);
                r.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
                r.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
                r.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
                r.Ccw(0x118, S370DasdCommand.ReadData, 0x600, 0, 12);
                csws[i] = r.Run(0x100);
                Assert.That(r.Slice(0x600, 12), Is.EqualTo(Fill(0xC3, 12)), "R3 data");
                Assert.That(r.Disk.Cylinder, Is.EqualTo(1));
            }

            Assert.That(csws[1], Is.EqualTo(csws[0]), "the same CSW (status, residual count, CCW address)");
            Assert.That(UnitStatus(csws[1]), Is.EqualTo(CeDe));
            Assert.That(real.Now, Is.GreaterThan(10_000_000), "real timing takes the seek and the rotation");
            // The channel subsystem takes each chained CCW at the next scheduler tick (seek, the
            // searches of R1 to R3 with their TICs, the read: 7 ticks of 10 us); the disk adds nothing.
            Assert.That(instant.Now, Is.LessThan(100_000), "instant timing: no seek or rotation time");
            Assert.That(instant.Disk.Now, Is.GreaterThan(10_000_000), "the disk's own time moved on by what the chain took");
        }

        [Test]
        public void Instant_timing_keeps_channel_end_then_device_end_of_a_3830_seek()
        {
            // The status order of Seek_on_a_3830_gives_channel_end_at_once_and_device_end_when_the_arm_arrives,
            // with the arm's 10 ms costing no machine time.
            _rig.Disk.InstantTiming = true;
            Seek(0x500, 1, 0);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            ulong first = _rig.Run(0x100);
            Assert.That(UnitStatus(first), Is.EqualTo(0x08), "channel end alone");
            ulong second = _rig.WaitInterruption();
            Assert.That(UnitStatus(second), Is.EqualTo(0x04), "device end alone, as a second interruption");
            Assert.That(_rig.Now, Is.LessThanOrEqualTo(20_000), "the arm's motion took no machine time");
            Assert.That(_rig.Disk.Busy, Is.False);
            Assert.That(_rig.Disk.Cylinder, Is.EqualTo(1));
        }

        [Test]
        public void Seek_one_cylinder_takes_10_ms()
        {
            Seek(0x500, 1, 0);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            _rig.Run(0x100);
            _rig.WaitInterruption();
            Assert.That(_rig.Now, Is.GreaterThanOrEqualTo(10_000_000).And.LessThan(10_020_000), "GA26-1592-5 page 3: one cylinder 10 ms, device end when the arm arrives");
        }

        [Test]
        public void Seek_on_a_3830_gives_channel_end_at_once_and_device_end_when_the_arm_arrives()
        {
            // GA26-1592-5 page 24: channel end after the seek address transfer, device end after
            // the access mechanism is positioned; page 14: the channel is free meanwhile.
            Seek(0x500, 1, 0);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            ulong first = _rig.Run(0x100);
            Assert.That(UnitStatus(first), Is.EqualTo(0x08), "channel end alone");
            Assert.That(_rig.Now, Is.LessThan(100_000), "channel end does not wait for the arm");
            Assert.That(_rig.Disk.Busy, Is.True, "drive busy while the arm moves");
            ulong second = _rig.WaitInterruption();
            Assert.That(UnitStatus(second), Is.EqualTo(0x04), "device end alone");
            Assert.That(_rig.Now, Is.GreaterThanOrEqualTo(10_000_000));
            Assert.That(_rig.Disk.Busy, Is.False);
        }

        [Test]
        public void Seek_on_a_3880_saves_the_address_and_moves_after_the_chain_with_busy_then_device_end()
        {
            // GA26-1661-9 pages 4-5/4-6: channel end and device end after the address transfer;
            // the motion starts when the chain ends; a command meanwhile gets busy, and device
            // end follows when the drive is no longer busy (page 2-9).
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 3);
            rig.Bytes(0x500, 0, 0, 0, 2, 0, 0);
            rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, 0, 6);
            ulong first = rig.Run(0x100);
            Assert.That(UnitStatus(first), Is.EqualTo(CeDe));
            Assert.That(rig.Disk.Cylinder, Is.EqualTo(2), "motion started at chain end");

            rig.Ccw(0x200, S370DasdCommand.NoOperation, 0, 0, 1);
            rig.Put32(72, 0x200);
            Assert.That(rig.Channels.StartIo(DasdTestRig.Address, false), Is.EqualTo(1));
            Assert.That(UnitStatus(rig.ReadCsw()), Is.EqualTo(0x10), "busy alone (page 2-8)");
            ulong de = rig.WaitInterruption();
            Assert.That(UnitStatus(de), Is.EqualTo(0x04), "device end after busy was presented");
        }

        [Test]
        public void Mount_raises_device_end_on_a_3330_and_attention_device_end_unit_exception_on_a_3380()
        {
            // GA26-1592-5 page 15; GA26-1661-9 pages 2-5 and 2-6.
            Assert.That(_rig.MountStatus, Is.EqualTo(0x04));
            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            Assert.That(rig.MountStatus, Is.EqualTo(0x85));
        }

        [Test]
        public void New_chain_during_the_erase_after_a_format_write_gets_control_unit_busy_then_control_unit_end()
        {
            // GA26-1592-5 page 19: short control unit busy (busy and status modifier), control
            // unit end at the end of the track.
            Seek(0x500, 1, 2);
            _rig.Bytes(0x506, 0xC0);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x00);
            _rig.Bytes(0x700, 0x00, 0x01, 0x00, 0x02, 0x01, 0x00, 0x00, 0x04, 0x01, 0x02, 0x03, 0x04);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            _rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            _rig.Ccw(0x120, S370DasdCommand.WriteCkd, 0x700, 0, 12);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));

            _rig.Ccw(0x200, S370DasdCommand.NoOperation, 0, 0, 1);
            _rig.Put32(72, 0x200);
            Assert.That(_rig.Channels.StartIo(DasdTestRig.Address, false), Is.EqualTo(1));
            Assert.That(UnitStatus(_rig.ReadCsw()), Is.EqualTo(0x50), "busy and status modifier");
            Assert.That(UnitStatus(_rig.WaitInterruption()), Is.EqualTo(0x20), "control unit end");
            Assert.That(UnitStatus(_rig.Run(0x200)), Is.EqualTo(CeDe), "free again");
        }

        [Test]
        public void Space_count_then_read_key_and_data_reads_the_next_record()
        {
            // GA26-1592-5 page 27, chain (a): Search ID (record n-1), TIC *-8, Space Count, Read KD.
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x01);
            _rig.Bytes(0x520, 0x02, 0x00, 0x14);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            _rig.Ccw(0x118, S370DasdCommand.SpaceCount, 0x520, DasdTestRig.CC, 3);
            _rig.Ccw(0x120, S370DasdCommand.ReadKeyAndData, 0x600, 0, 22);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));
            byte[] expected = new byte[22];
            expected[0] = 0xD2;
            expected[1] = 0xF2;
            Array.Fill(expected, (byte)0xB2, 2, 20);
            Assert.That(_rig.Slice(0x600, 22), Is.EqualTo(expected));
        }

        [Test]
        public void Read_and_reset_buffered_log_gives_format_6_usage_counts_then_zeros()
        {
            // GA26-1592-5 page 50 and Figure 32 (page 97).
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x03);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            _rig.Ccw(0x118, S370DasdCommand.ReadData, 0x600, 0, 12);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));

            _rig.Ccw(0x200, S370DasdCommand.ReadAndResetBufferedLog, 0x800, 0, 24);
            Assert.That(UnitStatus(_rig.Run(0x200)), Is.EqualTo(CeDe));
            byte[] log = _rig.Slice(0x800, 24);
            Assert.That(log[2], Is.EqualTo(0x10), "environmental data present");
            Assert.That(log[7], Is.EqualTo(0x60), "format 6");
            Assert.That(log[11], Is.EqualTo(12), "12 data bytes read");
            Assert.That(log[17], Is.EqualTo(1), "one Seek");

            Assert.That(UnitStatus(_rig.Run(0x200)), Is.EqualTo(CeDe));
            log = _rig.Slice(0x800, 24);
            Assert.That(log[11], Is.EqualTo(0), "counters reset");
            Assert.That(log[17], Is.EqualTo(0));
        }

        [Test]
        public void Search_for_a_missing_record_ends_with_no_record_found_after_two_index_points()
        {
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x09);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            _rig.Ccw(0x118, S370DasdCommand.ReadData, 0x600, 0, 12);
            ulong csw = _rig.Run(0x100);
            Assert.That(UnitStatus(csw), Is.EqualTo(CeDe | 0x02), "CE DE UC");
            byte[] sense = Sense();
            Assert.That(sense[1], Is.EqualTo(0x08), "sense byte 1 bit 4 no record found (Figure 24)");
        }

        [Test]
        public void Invalid_command_is_unit_check_with_command_reject()
        {
            _rig.Ccw(0x100, 0x2B, 0x600, 0, 1);
            ulong csw = _rig.Run(0x100);
            Assert.That(UnitStatus(csw), Is.EqualTo(0x02), "unit check in initial status (Figure 12)");
            byte[] sense = Sense();
            Assert.That(sense[0], Is.EqualTo(0x80), "command reject");
            Assert.That(sense[7], Is.EqualTo(0x01), "format 0 message 1, invalid command (Figure 26)");
            Assert.That(sense.Length, Is.EqualTo(24));
        }

        [Test]
        public void Write_data_not_chained_from_a_search_is_rejected_as_invalid_sequence()
        {
            _rig.Bytes(0x500, 0xC0);
            _rig.Ccw(0x100, S370DasdCommand.SetFileMask, 0x500, DasdTestRig.CC, 1);
            _rig.Ccw(0x108, S370DasdCommand.WriteData, 0x600, 0, 4);
            ulong csw = _rig.Run(0x100);
            Assert.That(UnitStatus(csw) & 0x02, Is.EqualTo(0x02));
            byte[] sense = Sense();
            Assert.That(sense[0], Is.EqualTo(0x80));
            Assert.That(sense[7], Is.EqualTo(0x02), "format 0 message 2, invalid sequence");
        }

        [Test]
        public void Write_data_then_read_it_back()
        {
            Seek(0x500, 1, 2);
            _rig.Bytes(0x506, 0xC0);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x01);
            _rig.Bytes(0x700, 0x11, 0x22, 0x33, 0x44, 0x55);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            _rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            _rig.Ccw(0x120, S370DasdCommand.WriteData, 0x700, DasdTestRig.SLI, 5);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));

            // The channel does not tell the device that a chain ended (open defect of the
            // channel interface); the test does what the channel subsystem has to do.

            _rig.Ccw(0x200, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x208, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x210, DasdTestRig.TIC, 0x208, 0, 0);
            _rig.Ccw(0x218, S370DasdCommand.ReadData, 0x800, 0, 16);
            Assert.That(UnitStatus(_rig.Run(0x200)), Is.EqualTo(CeDe));

            byte[] expected = new byte[16];
            Array.Copy(new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55 }, expected, 5);
            Assert.That(_rig.Slice(0x800, 16), Is.EqualTo(expected), "page 59: short count, zeros in the rest of the data area");

            CkdImage file = _rig.Reopen();
            Assert.That(file.TryReadRecord(1, 2, 1, out _, out _, out byte[] onDisk), Is.True);
            Assert.That(onDisk, Is.EqualTo(expected), "the write reached the image file");
        }

        [Test]
        public void Write_ckd_after_R0_formats_the_track_and_erases_the_old_records()
        {
            Seek(0x500, 1, 2);
            _rig.Bytes(0x506, 0xC0);
            _rig.Bytes(0x510, 0x00, 0x01, 0x00, 0x02, 0x00);
            _rig.Bytes(0x700, 0x00, 0x01, 0x00, 0x02, 0x01, 0x02, 0x00, 0x04, 0xC1, 0xC2, 0x01, 0x02, 0x03, 0x04);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            _rig.Ccw(0x110, S370DasdCommand.SearchIdEqual, 0x510, DasdTestRig.CC, 5);
            _rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            _rig.Ccw(0x120, S370DasdCommand.WriteCkd, 0x700, 0, 14);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));

            CkdImage file = _rig.Reopen();
            byte[] track = file.ReadTrack(1, 2);
            Assert.That(CkdTrack.CountRecords(track), Is.EqualTo(2), "R0 and the new R1; old R2 and R3 erased (page 19)");
            Assert.That(file.TryReadRecord(1, 2, 1, out CkdRecordCount c, out byte[] key, out byte[] data), Is.True);
            Assert.That(c.KeyLength, Is.EqualTo(2));
            Assert.That(key, Is.EqualTo(new byte[] { 0xC1, 0xC2 }));
            Assert.That(data, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        }

        [Test]
        public void Search_key_equal_then_read_data_reads_that_record()
        {
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0xD2, 0xF2);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.SearchKeyEqual, 0x510, DasdTestRig.CC | DasdTestRig.SLI, 2);
            _rig.Ccw(0x110, DasdTestRig.TIC, 0x108, 0, 0);
            _rig.Ccw(0x118, S370DasdCommand.ReadData, 0x600, 0, 20);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x600, 20), Is.EqualTo(Fill(0xB2, 20)));
        }

        [Test]
        public void Multitrack_search_key_moves_on_to_the_next_head_at_index()
        {
            // Figure 13: Seek, Read HA, Search Key Equal multitrack, TIC *-8, then read.
            _rig.WriteTrack(1, 3, (new byte[] { 0xE7, 0xE7 }, Fill(0x77, 8)));
            Seek(0x500, 1, 2);
            _rig.Bytes(0x510, 0xE7, 0xE7);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.ReadHomeAddress, 0x580, DasdTestRig.CC, 5);
            _rig.Ccw(0x110, S370DasdCommand.SearchKeyEqual | S370DasdCommand.Multitrack, 0x510, DasdTestRig.CC | DasdTestRig.SLI, 2);
            _rig.Ccw(0x118, DasdTestRig.TIC, 0x110, 0, 0);
            _rig.Ccw(0x120, S370DasdCommand.ReadData, 0x600, 0, 8);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x580, 5), Is.EqualTo(new byte[] { 0, 0, 1, 0, 2 }), "home address F CC HH");
            Assert.That(_rig.Slice(0x600, 8), Is.EqualTo(Fill(0x77, 8)));
            Assert.That(_rig.Disk.Head, Is.EqualTo(3));
        }

        [Test]
        public void Read_ipl_reads_record_1_of_cylinder_0_head_0()
        {
            _rig.WriteTrack(0, 0, (Array.Empty<byte>(), new byte[] { 0x00, 0x08, 0x00, 0x00, 0x06, 0x00, 0x00, 0x18 }));
            _rig.Ccw(0x100, S370DasdCommand.ReadIpl, 0x600, 0, 8);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x600, 8), Is.EqualTo(new byte[] { 0x00, 0x08, 0x00, 0x00, 0x06, 0x00, 0x00, 0x18 }));
        }

        [Test]
        public void Read_data_of_an_end_of_file_record_gives_unit_exception()
        {
            _rig.WriteTrack(2, 0, (Array.Empty<byte>(), Array.Empty<byte>()));
            Seek(0x500, 2, 0);
            _rig.Ccw(0x100, S370DasdCommand.Seek, 0x500, DasdTestRig.CC, 6);
            _rig.Ccw(0x108, S370DasdCommand.ReadData, 0x600, DasdTestRig.SLI, 4);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(CeDe | 0x01), "page 69: zero data length is end of file");
        }

        [Test]
        public void Seek_against_the_file_mask_is_file_protected()
        {
            Seek(0x500, 1, 0);
            _rig.Bytes(0x506, 0x18);
            _rig.Ccw(0x100, S370DasdCommand.SetFileMask, 0x506, DasdTestRig.CC, 1);
            _rig.Ccw(0x108, S370DasdCommand.Seek, 0x500, 0, 6);
            Assert.That(UnitStatus(_rig.Run(0x100)) & 0x02, Is.EqualTo(0x02));
            Assert.That(Sense()[1], Is.EqualTo(0x04), "sense byte 1 bit 5 file protected (page 28)");
        }

        [Test]
        public void Sense_id_is_not_in_the_3830_table_but_the_3880_answers_it()
        {
            _rig.Ccw(0x100, S370DasdCommand.SenseId, 0x600, 0, 7);
            Assert.That(UnitStatus(_rig.Run(0x100)), Is.EqualTo(0x02));

            using var rig = new DasdTestRig(S370DasdProfile.Ibm3380(), "3380", 2);
            rig.Ccw(0x100, S370DasdCommand.SenseId, 0x600, 0, 7);
            Assert.That(UnitStatus(rig.Run(0x100)), Is.EqualTo(CeDe));
            Assert.That(rig.Slice(0x600, 7), Is.EqualTo(new byte[] { 0xFF, 0x38, 0x80, 0x03, 0x33, 0x80, 0x02 }), "GA26-1661-9 Figure 4-3");
        }

        private static byte[] Fill(byte value, int n)
        {
            byte[] b = new byte[n];
            Array.Fill(b, value);
            return b;
        }

        private static int UnitStatus(ulong csw) => (int)((csw >> 24) & 0xFF);

        private static int ChannelStatus(ulong csw) => (int)((csw >> 16) & 0xFF);

        private void Seek(uint at, int cylinder, int head)
        {
            _rig.Bytes(at, 0, 0, (byte)(cylinder >> 8), (byte)cylinder, 0, (byte)head);
        }

        private byte[] Sense()
        {
            _rig.Ccw(0x300, S370DasdCommand.Sense, 0x900, 0, 24);
            Assert.That(UnitStatus(_rig.Run(0x300)), Is.EqualTo(CeDe));
            return _rig.Slice(0x900, 24);
        }
    }
}
