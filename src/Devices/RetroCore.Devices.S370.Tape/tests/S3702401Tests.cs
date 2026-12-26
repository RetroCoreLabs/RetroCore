//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// IBM 2401 tape units on a 2803 tape control, through the real channel subsystem
    /// (A22-6866-4: commands Figure 14 page 12, timing Figures 12 and 39 pages 9 and 50, status
    /// and sense pages 21-26).
    /// </summary>
    [TestFixture]
    public sealed class S3702401Tests
    {
        private const byte BusyStatusModifier = 0x50;
        private const byte ControlUnitEnd = 0x20;
        private const byte DeviceEnd = 0x04;

        [Test]
        public void A_2401_reports_device_type_2401_and_reads_back_what_it_wrote()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            Assert.That(rig.Drive.DeviceType, Is.EqualTo(0x2401));
            rig.Bytes(0x1000, TapeTestRig.Fill(5, 300));
            rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, TapeTestRig.SLI, 300);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            rig.Ccw(0x100, S370TapeCommand.Rewind, 0, 0, 1);
            rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(rig.WaitInterruption(tickNs: 100_000)), Is.EqualTo(DeviceEnd));
            rig.Ccw(0x100, S370TapeCommand.Read, 0x3000, TapeTestRig.SLI, 300);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(rig.Slice(0x3000, 300), Is.EqualTo(TapeTestRig.Fill(5, 300)));
        }

        [Test]
        public void Sense_gives_six_bytes_with_nrzi_track_bits_on_a_model_2()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            WriteOne(rig, 100);

            // Page 22: "a maximum of six can be transferred"; a count of 24 with SLI leaves 18.
            rig.Ccw(0x100, S370TapeCommand.Sense, 0x7000, TapeTestRig.SLI, 24);
            ulong csw = rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.Residual(csw), Is.EqualTo(18));
            byte[] s = rig.Slice(0x7000, 6);
            Assert.That(s[0], Is.EqualTo(0));
            Assert.That(s[1], Is.EqualTo(0x40 | 0x04), "page 24: TU status A, write status");
            Assert.That(s[2], Is.EqualTo(0x03), "page 25: bits 6 and 7 after a properly executed operation (NRZI)");
            Assert.That(s[3], Is.EqualTo(0), "page 25: not PE, not backward");
        }

        [Test]
        public void A_model_5_shows_phase_encoding_in_sense_byte_3()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(5));
            WriteOne(rig, 100);
            byte[] s = rig.Sense();
            Assert.That(s[3], Is.EqualTo(0x04), "page 25 bit 5: set to PE recording mode");
            Assert.That(s[2], Is.EqualTo(0), "page 25: PE byte 2 holds only maintenance aid bits");
        }

        [Test]
        public void Write_at_load_point_then_away_from_it_takes_the_figure_39_times()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            rig.Bytes(0x1000, TapeTestRig.Fill(1, 1000));
            rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, TapeTestRig.SLI, 1000);

            // Model 2 on a PE control: load point 64 ms + backward/forward before write 22.4 ms +
            // gap 8.0 ms + 1000 bytes at 16.7 us.
            long t = rig.Timed(0x100, out _);
            Assert.That(t, Is.GreaterThanOrEqualTo(111_100_000).And.LessThan(111_120_000));

            // Forward after forward: gap and bytes only.
            t = rig.Timed(0x100, out _);
            Assert.That(t, Is.GreaterThanOrEqualTo(24_700_000).And.LessThan(24_720_000));

            // Read backward after a write: forward/backward after write 20.8 ms.
            rig.Ccw(0x100, S370TapeCommand.ReadBackward, 0x3000, TapeTestRig.SLI, 1000);
            t = rig.Timed(0x100, out ulong csw);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(t, Is.GreaterThanOrEqualTo(45_500_000).And.LessThan(45_520_000));
        }

        [Test]
        public void Write_tape_mark_on_an_nrzi_control_takes_the_figure_39_time()
        {
            S370TapeControl control = new S370TapeControl(S370TapeControlModel.Ibm2803Model1, false, false);
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(1), control);
            WriteOne(rig, 100);
            rig.Ccw(0x100, S370TapeCommand.WriteTapeMark, 0, 0, 1);
            long start = rig.Now;
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(TapeTestRig.UnitStatus(rig.WaitInterruption()), Is.EqualTo(DeviceEnd));

            // NRZI control 2803/4 Model 1, Model 1, nine-track 800 bpi: 44 ms.
            Assert.That(rig.Now - start, Is.GreaterThanOrEqualTo(44_000_000).And.LessThan(44_020_000));
        }

        [Test]
        public void Rewind_holds_the_2803_for_the_disconnect_time_then_control_unit_end_goes_alone()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            S370TapeDrive second = rig.AddDrive(0x481, S370TapeProfile.Ibm2401(2));

            // Ten blocks of 32000 bytes: 406 inches, a rewind of about 1.2 s, longer than 30 ms.
            for (int i = 0; i < 10; i++) WriteOne(rig, 32000);
            rig.Ccw(0x100, S370TapeCommand.Rewind, 0, 0, 1);
            long start = rig.Now;
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));

            // Page 11: the control is freed after the rewind disconnect time (Figure 39: 30 ms).
            rig.Ccw(0x200, S370TapeCommand.NoOperation, 0, 0, 1);
            Assert.That(rig.StartAt(0x481, 0x200), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(BusyStatusModifier));

            // Page 21 bit 2 item 1, page 29: the CUE alone, at the refused unit's address.
            ushort from = rig.WaitAny(out ulong csw);
            Assert.That(from, Is.EqualTo(0x481));
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(ControlUnitEnd));
            Assert.That(rig.Now - start, Is.GreaterThanOrEqualTo(30_000_000).And.LessThan(30_020_000));

            // The control is free while the first unit still rewinds.
            Assert.That(rig.Drive.Busy, Is.True);
            Assert.That(rig.StartAt(0x481, 0x200), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(second.Busy, Is.False);

            from = rig.WaitAny(out csw);
            Assert.That(from, Is.EqualTo(TapeTestRig.Address));
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(DeviceEnd), "page 11: device end at load point");
        }

        [Test]
        public void Forward_space_holds_the_2803_and_its_device_end_carries_control_unit_end()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(4));
            rig.AddDrive(0x481, S370TapeProfile.Ibm2401(4));
            WriteOne(rig, 500);
            rig.Ccw(0x100, S370TapeCommand.BackspaceBlock, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            rig.Ccw(0x200, S370TapeCommand.NoOperation, 0, 0, 1);
            Assert.That(rig.StartAt(0x481, 0x200), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(rig.ReadCsw()), Is.EqualTo(BusyStatusModifier), "page 22: busy with status modifier, TCU busy");
            ushort from = rig.WaitAny(out ulong csw);
            Assert.That(from, Is.EqualTo(TapeTestRig.Address));
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(DeviceEnd | ControlUnitEnd));
        }

        [Test]
        public void Rewind_unload_ends_after_45_ms_and_the_unit_stays_busy_while_it_unloads()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            byte[] block = TapeTestRig.Fill(3, 32000);
            rig.Bytes(0x10000, block);
            for (int i = 0; i < 40; i++)
            {
                rig.Ccw(0x100, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, 32000);
                rig.Run(0x100, tickNs: 1_000_000);
            }

            rig.Ccw(0x100, S370TapeCommand.RewindUnload, 0, 0, 1);
            long start = rig.Now;
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            ulong csw = rig.WaitInterruption();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(DeviceEnd | ControlUnitEnd | TapeTestRig.UnitCheck), "page 11");
            Assert.That(rig.Now - start, Is.GreaterThanOrEqualTo(45_000_000).And.LessThan(45_020_000), "Figure 39: 45 ms");

            // 40 blocks of 32000 bytes at 800 bpi: 40 * (40 + 0.6) in = 1624 in; Figure 39 Model 2
            // rewind-unload full reel 1.5 minutes.
            Assert.That(rig.Drive.Busy, Is.True);
            long unload = (long)Math.Round(90e9 * 1624.0 / 28800.0);
            while (rig.Drive.Busy) rig.Tick(1_000_000);
            Assert.That(rig.Now - start, Is.GreaterThanOrEqualTo(unload).And.LessThan(unload + 2_000_000));
            Assert.That(rig.Drive.Ready, Is.False);
            Assert.That(rig.Sense()[0] & 0x40, Is.EqualTo(0x40), "intervention required");
        }

        [Test]
        public void Sense_to_a_unit_that_is_not_ready_ends_normally_and_device_end_follows_when_it_becomes_ready()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(3));
            rig.Drive.Remove();
            byte[] s = rig.Sense();
            Assert.That(s[0], Is.EqualTo(0x40), "intervention required");
            Assert.That(s[1] & 0x60, Is.EqualTo(0x20), "TU status B only: not ready");

            // Page 15: "A second device end is signaled when the tape unit becomes ready".
            rig.Reload(true);
            Assert.That(TapeTestRig.UnitStatus(rig.WaitInterruption()), Is.EqualTo(DeviceEnd));
        }

        [Test]
        public void Nine_track_mode_set_800_takes_effect_at_the_next_write_from_load_point_with_dual_density()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(4, dualDensity: true));
            rig.Ccw(0x100, S370TapeCommand.ModeSet800, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(rig.Sense()[3] & 0x04, Is.EqualTo(0x04), "page 15: the unit keeps its setting until a write at load point");
            WriteOne(rig, 100);
            Assert.That(rig.Drive.Density, Is.EqualTo(S370TapeDensity.Nrzi800));
            Assert.That(rig.Sense()[3] & 0x04, Is.EqualTo(0));
        }

        [Test]
        public void Without_dual_density_a_model_4_writes_1600_whatever_the_mode()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(4));
            rig.Ccw(0x100, S370TapeCommand.ModeSet800, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            WriteOne(rig, 100);
            Assert.That(rig.Drive.Density, Is.EqualTo(S370TapeDensity.PhaseEncoded1600), "page 15");
        }

        [Test]
        public void Nine_track_mode_set_is_a_no_op_on_a_model_1_to_3()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            rig.Ccw(0x100, S370TapeCommand.ModeSet1600, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            WriteOne(rig, 100);
            Assert.That(rig.Drive.Density, Is.EqualTo(S370TapeDensity.Nrzi800), "Figure 14: NOP for Models 1-3");
        }

        [Test]
        public void Request_track_in_error_on_a_pe_unit_is_a_no_op()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(5));
            rig.Ccw(0x100, S370TapeCommand.RequestTrackInError, 0x1000, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "Figure 14 note 5");
        }

        [Test]
        public void A_command_figure_14_does_not_list_is_command_reject()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(5));
            rig.Ccw(0x100, S370TapeCommand.DataSecurityErase, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(rig.Sense()[0] & 0x80, Is.EqualTo(0x80), "reference behaviour");
        }

        [TestCase((byte)0x0B)] // diagnostic, the CE panel plug not in (Y22-2853-1 page 113)
        [TestCase((byte)0xD3)] // reserved nine-track pattern
        [TestCase((byte)0xA3)] // seven-track mode set without the feature
        public void Any_other_code_ending_011_is_a_no_op_at_initial_selection(byte command)
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(5));
            rig.Ccw(0x100, command, 0, TapeTestRig.SLI, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "Y22-2853-1 page 112");
        }

        [Test]
        public void Request_track_in_error_after_a_write_takes_the_byte_without_effect()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            WriteOne(rig, 100);
            rig.Memory[0x2F00] = 0x80;
            rig.Ccw(0x100, S370TapeCommand.RequestTrackInError, 0x2F00, 0, 1);
            ulong csw = rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.Residual(csw), Is.EqualTo(0));
            Assert.That(rig.Drive.RequestedTrackInError, Is.EqualTo(0));
        }

        [Test]
        public void Blank_tape_is_equipment_check()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(2));
            rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe | TapeTestRig.UnitCheck));
            Assert.That(rig.Sense()[0], Is.EqualTo(0x10), "reference behaviour");
        }

        [Test]
        public void Converter_on_mode_set_without_the_data_converter_is_rejected_but_sets_the_rest()
        {
            S370TapeControl control = new S370TapeControl(S370TapeControlModel.Ibm2803Model2, true, false);
            Assert.That(control.ConverterOn, Is.False, "Figure 14 note 2: reset condition X'33'");
            control.ApplyModeSet1(0x2B);
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401SevenTrack(2), control);
            rig.Ccw(0x100, 0x13, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(rig.Sense()[0], Is.EqualTo(0x80), "page 23 byte 0 bit 0");
            Assert.That(control.SevenTrackDensity, Is.EqualTo(200));
            Assert.That(control.EvenParity, Is.False);
            Assert.That(control.TranslatorOn, Is.False);
            Assert.That(control.ConverterOn, Is.False);
        }

        [Test]
        public void A_2401_needs_a_2803_and_models_4_to_6_need_a_model_2_control()
        {
            Assert.Throws<ArgumentException>(() => _ = new S370TapeDrive(S370TapeProfile.Ibm2401(4), () => 0, new S370TapeControl(S370TapeControlModel.Ibm2803Model1, false, false)));
            Assert.Throws<ArgumentException>(() => _ = new S370TapeDrive(S370TapeProfile.Ibm2401(2), () => 0, new S370TapeControl()));
            Assert.Throws<ArgumentException>(() => _ = new S370TapeDrive(S370TapeProfile.Ibm3420Model4(), () => 0, new S370TapeControl(S370TapeControlModel.Ibm2803Model2, false, false)));
            Assert.Throws<ArgumentOutOfRangeException>(() => S370TapeProfile.Ibm2401SevenTrack(4));
        }

        [Test]
        public void On_a_model_3_a_backspace_turns_tape_indicate_off_and_the_next_write_gives_no_unit_exception()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm2401(3));
            byte[] block = new byte[65535];
            rig.Bytes(0x10000, block);
            int needed = (int)Math.Ceiling(28308.0 / ((65535.0 / 800.0) + 0.6));
            // One block more than reaching the marker takes, so a backspace stays past it.
            for (int i = 0; i <= needed; i++)
            {
                rig.Ccw(0x100, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, 65535);
                rig.Run(0x100, tickNs: 1_000_000);
            }

            Assert.That(rig.Drive.TapeIndicate, Is.True);
            rig.Ccw(0x100, S370TapeCommand.BackspaceBlock, 0, 0, 1);
            rig.Run(0x100, tickNs: 1_000_000);
            rig.WaitInterruption(tickNs: 1_000_000);

            // Figure 15 (page 14): TI turned off anywhere in the EOT area for Models 1, 2 and 3.
            Assert.That(rig.Drive.TapeIndicate, Is.False);
            rig.Ccw(0x100, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, 100);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100, tickNs: 1_000_000)), Is.EqualTo(TapeTestRig.CeDe));
        }

        private static void WriteOne(TapeTestRig rig, ushort length)
        {
            rig.Bytes(0x10000, TapeTestRig.Fill(1, length));
            rig.Ccw(0x7D00, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, length);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x7D00, tickNs: 100_000)), Is.EqualTo(TapeTestRig.CeDe));
        }
    }
}
