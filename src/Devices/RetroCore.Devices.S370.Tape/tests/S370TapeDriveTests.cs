//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// Channel programs through the real <see cref="S370ChannelSubsystem"/> against a 3420
    /// with a tape image (IBM GA32-0021-1 section 2 "Commands" and section 4 "Status and Sense").
    /// </summary>
    [TestFixture]
    public sealed class S370TapeDriveTests
    {
        private TapeTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new TapeTestRig(S370TapeProfile.Ibm3420Model3());

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Chain_writes_blocks_and_tape_marks_then_rewind_and_read_back()
        {
            WriteStandardTape();
            Assert.That(_rig.Image.BlockCount, Is.EqualTo(6), "A B TM C TM TM");
            Assert.That(_rig.Drive.Position, Is.EqualTo(6));

            // Rewind: channel end now, device end at load point.
            Rewind();
            Assert.That(_rig.Drive.AtLoadPoint, Is.True);

            // Read A and B with exact counts, then the tape mark.
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.CC, 100);
            _rig.Ccw(0x108, S370TapeCommand.Read, 0x3000, 0, 200);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.ChannelStatus(csw), Is.EqualTo(0), "exact counts: no incorrect length");
            Assert.That(_rig.Slice(0x2000, 100), Is.EqualTo(TapeTestRig.Fill(0x10, 100)));
            Assert.That(_rig.Slice(0x3000, 200), Is.EqualTo(TapeTestRig.Fill(0x40, 200)));

            _rig.Ccw(0x100, S370TapeCommand.Read, 0x4000, TapeTestRig.SLI, 300);
            csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe | TapeTestRig.UnitException), "page 23: tape mark sets unit exception with CE DE");
            Assert.That(TapeTestRig.Residual(csw), Is.EqualTo(300), "no data from a tape mark");

            // The file survives a close and reopen.
            _rig.Reload(false);
            Assert.That(_rig.Image.BlockCount, Is.EqualTo(6));
            Assert.That(_rig.Image.ReadBlock(3), Is.EqualTo(TapeTestRig.Fill(0x70, 300)));
            Assert.That(_rig.Image.IsTapeMark(2), Is.True);
        }

        [Test]
        public void Read_of_a_longer_block_with_a_short_count_gives_incorrect_length()
        {
            WriteStandardTape();
            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, 0, 50);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.ChannelStatus(csw), Is.EqualTo(0x40), "long block on input");
            Assert.That(_rig.Drive.Position, Is.EqualTo(1), "the tape still passed the whole block");
        }

        [Test]
        public void Write_without_sli_gets_incorrect_length_from_the_channel()
        {
            // The tape control asks for bytes until the channel stops it, so the block is as long
            // as the CCW count. The channel model then gives incorrect length, the "long block on
            // output" of GA22-7000 (the device requested a byte after the area was exhausted).
            _rig.Bytes(0x1000, TapeTestRig.Fill(1, 80));
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, 0, 80);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.ChannelStatus(csw), Is.EqualTo(0x40));
            Assert.That(_rig.Image.BlockLength(0), Is.EqualTo(80), "the block is the CCW count long");
        }

        [Test]
        public void Read_backward_stores_the_block_downwards_and_leaves_backward_status()
        {
            WriteStandardTape();
            Rewind();
            ForwardSpaceBlocks(2);

            // Read backward B: the data address is the LAST byte of the area.
            _rig.Ccw(0x100, S370TapeCommand.ReadBackward, 0x30C7, 0, 200);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.ChannelStatus(csw), Is.EqualTo(0));
            Assert.That(_rig.Slice(0x3000, 200), Is.EqualTo(TapeTestRig.Fill(0x40, 200)));
            Assert.That(_rig.Drive.Position, Is.EqualTo(1));
            Assert.That(_rig.Sense()[3] & 0x02, Is.EqualTo(0x02), "sense byte 3 bit 6 Backward");
        }

        [Test]
        public void Read_backward_at_load_point_is_unit_check()
        {
            WriteStandardTape();
            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.ReadBackward, 0x30C7, TapeTestRig.SLI, 200);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe | TapeTestRig.UnitCheck));
            Assert.That(_rig.Sense()[1] & 0x08, Is.EqualTo(0x08), "sense byte 1 bit 4 Load Point");
        }

        [Test]
        public void Forward_space_file_passes_the_tape_mark_without_unit_exception()
        {
            WriteStandardTape();
            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.ForwardSpaceFile, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            _rig.Ccw(0x108, S370TapeCommand.Read, 0x2000, 0, 300);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_rig.Slice(0x2000, 300), Is.EqualTo(TapeTestRig.Fill(0x70, 300)), "block C, the first of file 2");
        }

        [Test]
        public void Backspace_file_stops_on_the_load_point_side_of_the_tape_mark()
        {
            WriteStandardTape();

            // From the end (after TM TM): BSF stops before the last tape mark.
            _rig.Ccw(0x100, S370TapeCommand.BackspaceFile, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd), "initial status channel end");
            ulong csw = _rig.WaitInterruption();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x04), "device end, no unit exception (page 26)");
            Assert.That(_rig.Drive.Position, Is.EqualTo(5));
        }

        [Test]
        public void Forward_space_block_over_a_tape_mark_gives_unit_exception_with_device_end()
        {
            WriteStandardTape();
            Rewind();
            ForwardSpaceBlocks(2);
            _rig.Ccw(0x100, S370TapeCommand.ForwardSpaceBlock, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            ulong csw = _rig.WaitInterruption();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x24 | TapeTestRig.UnitException), "page 26: DE UE; page 37 bit 2 item 2: Control Unit End with it");
        }

        [Test]
        public void Backspace_block_over_a_tape_mark_gives_unit_exception()
        {
            WriteStandardTape();
            _rig.Ccw(0x100, S370TapeCommand.BackspaceBlock, 0, 0, 1);
            _rig.Run(0x100);
            ulong csw = _rig.WaitInterruption();

            // Page 26: DE UE; page 37 bit 2 item 2: Control Unit End with it.
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x24 | TapeTestRig.UnitException));
        }

        [Test]
        public void Write_to_a_file_protected_reel_is_command_reject()
        {
            WriteStandardTape();
            _rig.Reload(false);
            Assert.That(_rig.Drive.FileProtected, Is.True);

            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, 0, 10);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.UnitCheck), "unit check in initial status");
            byte[] sense = _rig.Sense();
            Assert.That(sense[0], Is.EqualTo(0x80), "sense byte 0 bit 0 command reject (page 39)");
            Assert.That(sense[1] & 0x02, Is.EqualTo(0x02), "sense byte 1 bit 6 file protect");

            _rig.Ccw(0x100, S370TapeCommand.WriteTapeMark, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(_rig.Image.BlockCount, Is.EqualTo(6), "nothing written");
        }

        [Test]
        public void Unknown_command_is_command_reject()
        {
            _rig.Ccw(0x100, 0x05, 0x1000, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(_rig.Sense()[0], Is.EqualTo(0x80));
        }

        [Test]
        public void No_operation_keeps_the_sense_bytes()
        {
            _rig.Ccw(0x100, 0x05, 0x1000, 0, 1);
            _rig.Run(0x100);
            _rig.Ccw(0x100, S370TapeCommand.NoOperation, 0, TapeTestRig.SLI, 1);
            _rig.Run(0x100);
            Assert.That(_rig.Sense()[0], Is.EqualTo(0x80), "page 27: NOP does not reset sense");
        }

        [Test]
        public void Write_one_block_takes_access_time_plus_block_and_gap_at_tape_speed()
        {
            // Model 3, 1600 BPI: write access 4.0 ms; 1000 bytes / 1600 BPI + 0.6 in gap at 75 ips.
            _rig.Bytes(0x1000, TapeTestRig.Fill(1, 1000));
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, TapeTestRig.SLI, 1000);
            long start = _rig.Now;
            _rig.Run(0x100);
            long expected = 4_000_000 + (long)Math.Round(((1000.0 / 1600.0) + 0.6) * 1e9 / 75.0);
            Assert.That(_rig.Now - start, Is.GreaterThanOrEqualTo(expected).And.LessThan(expected + 20_000));
        }

        [Test]
        public void Rewind_time_is_the_full_reel_time_in_proportion_to_the_distance()
        {
            // 40 blocks of 32000 bytes at 1600 BPI = 40 * (20 in + 0.6 in) = 824 in.
            byte[] block = TapeTestRig.Fill(3, 32000);
            _rig.Bytes(0x10000, block);
            for (int i = 0; i < 40; i++)
            {
                _rig.Ccw(0x100, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, 32000);
                _rig.Run(0x100);
            }

            _rig.Ccw(0x100, S370TapeCommand.Rewind, 0, 0, 1);
            long start = _rig.Now;
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(_rig.Drive.Busy, Is.True);
            ulong csw = _rig.WaitInterruption(tickNs: 1_000_000);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x04), "device end at load point");
            long expected = (long)Math.Round(60e9 * 824.0 / 28800.0);
            Assert.That(_rig.Now - start, Is.GreaterThanOrEqualTo(expected).And.LessThan(expected + 2_000_000), "Figure 1: 60 s for 2400 feet");
        }

        [Test]
        public void Start_io_while_rewinding_is_busy()
        {
            WriteStandardTape();
            _rig.Ccw(0x100, S370TapeCommand.Rewind, 0, 0, 1);
            _rig.Run(0x100);
            _rig.Ccw(0x108, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            _rig.Put32(72, 0x108);
            Assert.That(_rig.Channels.StartIo(TapeTestRig.Address, false), Is.EqualTo(1));
            Assert.That(TapeTestRig.UnitStatus(_rig.ReadCsw()) & TapeTestRig.Busy, Is.EqualTo(TapeTestRig.Busy));
        }

        [Test]
        public void Rewind_unload_gives_device_end_control_unit_end_unit_check_then_not_ready()
        {
            WriteStandardTape();
            _rig.Ccw(0x100, S370TapeCommand.RewindUnload, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.ChannelEnd));
            ulong csw = _rig.WaitInterruption();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x04 | 0x20 | TapeTestRig.UnitCheck), "page 25 note");
            Assert.That(_rig.Drive.Ready, Is.False);
            byte[] sense = _rig.Sense();
            Assert.That(sense[0] & 0x40, Is.EqualTo(0x40), "intervention required");
            Assert.That(sense[1] & 0x20, Is.EqualTo(0x20), "TU status B: not ready");

            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
        }

        [Test]
        public void Mode_set_6250_on_a_model_4_shows_in_sense_byte_6()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm3420Model4());
            rig.Ccw(0x100, S370TapeCommand.ModeSet6250, 0, TapeTestRig.SLI, 1);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "non-motion: CE DE initial");
            byte[] sense = rig.Sense();
            Assert.That(sense[6], Is.EqualTo(0x20 | 0x10 | 0x0B), "dual density, not 1600, model 4 = 1011");
            Assert.That(sense[3] & 0x04, Is.EqualTo(0), "not in 1600 BPI");
            Assert.That(sense[5], Is.EqualTo(0x40), "new subsystem");
        }

        [Test]
        public void Mode_set_6250_on_a_model_3_is_a_no_op()
        {
            _rig.Ccw(0x100, S370TapeCommand.ModeSet6250, 0, TapeTestRig.SLI, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_rig.Drive.Density, Is.EqualTo(S370TapeDensity.PhaseEncoded1600));
        }

        [TestCase((byte)0x43)]
        [TestCase((byte)0xE3)]
        public void An_unlisted_mode_set_type_code_is_a_no_op(byte command)
        {
            _rig.Ccw(0x100, command, 0, TapeTestRig.SLI, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "page 10 item 2: no command reject");
        }

        [Test]
        public void Set_diagnose_is_command_reject()
        {
            _rig.Ccw(0x100, S370TapeCommand.SetDiagnose, 0x2000, TapeTestRig.SLI, 4);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(_rig.Sense()[0] & 0x80, Is.EqualTo(0x80), "reference behaviour");
        }

        [TestCase(S370TapeCommand.Read, (byte)0x0E)]
        [TestCase(S370TapeCommand.ForwardSpaceBlock, (byte)0x26)] // device end, control unit end, unit check
        [TestCase(S370TapeCommand.ForwardSpaceFile, (byte)0x26)]
        public void Blank_tape_is_equipment_check_with_the_tape_bottomed(byte command, byte expected)
        {
            _rig.Bytes(0x1000, new byte[] { 1, 2, 3 });
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, 0, 3);
            _rig.Run(0x100);
            _rig.Ccw(0x100, command, 0x2000, TapeTestRig.SLI, 10);
            ulong csw = _rig.Run(0x100);
            byte seen = TapeTestRig.UnitStatus(csw);
            if (seen == TapeTestRig.ChannelEnd) seen = TapeTestRig.UnitStatus(_rig.WaitInterruption());
            Assert.That(seen, Is.EqualTo(expected));
            byte[] sense = _rig.Sense();
            Assert.That(sense[0], Is.EqualTo(0x10), "equipment check, reference behaviour");
            Assert.That(sense[7], Is.EqualTo(0x60), "page 44: tape bottomed left and right");
            Assert.That(_rig.Drive.Position, Is.EqualTo(1));
            Assert.That(_rig.Sense()[0], Is.EqualTo(0x10), "kept until the next command");
            _rig.Ccw(0x100, S370TapeCommand.ModeSet1600, 0, TapeTestRig.SLI, 1);
            _rig.Run(0x100);
            Assert.That(_rig.Sense()[7], Is.EqualTo(0));
        }

        [Test]
        public void Write_past_the_end_of_tape_marker_gives_unit_exception()
        {
            // 2359 feet = 28308 in. Blocks of 65535 bytes at 1600 BPI are 40.96 + 0.6 in each.
            byte[] block = new byte[65535];
            _rig.Bytes(0x10000, block);
            int needed = (int)Math.Ceiling(28308.0 / ((65535.0 / 1600.0) + 0.6));
            for (int i = 0; i < needed - 1; i++)
            {
                _rig.Ccw(0x100, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, 65535);
                Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "block " + i);
            }

            _rig.Ccw(0x100, S370TapeCommand.Write, 0x10000, TapeTestRig.SLI, 65535);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe | TapeTestRig.UnitException), "page 38: tape indicate during a write");
            Assert.That(_rig.Sense()[4] & 0x20, Is.EqualTo(0x20), "sense byte 4 bit 2 tape indicate");
        }

        /// <summary>
        /// A (100 bytes) B (200) TM C (300) TM TM, written by one chained channel program.
        /// </summary>
        private void WriteStandardTape()
        {
            _rig.Bytes(0x1000, TapeTestRig.Fill(0x10, 100));
            _rig.Bytes(0x1100, TapeTestRig.Fill(0x40, 200));
            _rig.Bytes(0x1200, TapeTestRig.Fill(0x70, 300));
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, TapeTestRig.CC | TapeTestRig.SLI, 100);
            _rig.Ccw(0x108, S370TapeCommand.Write, 0x1100, TapeTestRig.CC | TapeTestRig.SLI, 200);
            _rig.Ccw(0x110, S370TapeCommand.WriteTapeMark, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            _rig.Ccw(0x118, S370TapeCommand.Write, 0x1200, TapeTestRig.CC | TapeTestRig.SLI, 300);
            _rig.Ccw(0x120, S370TapeCommand.WriteTapeMark, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            _rig.Ccw(0x128, S370TapeCommand.WriteTapeMark, 0, TapeTestRig.SLI, 1);
            ulong csw = _rig.Run(0x100);

            // The last command is a motion command without chaining: channel end goes to the
            // program at once, device end comes as its own interruption (page 24).
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.ChannelEnd), "channel end");
            csw = _rig.WaitInterruption();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x04), "device end, no unit check or exception");
        }

        [Test]
        public void A_rewind_goes_on_through_an_IO_system_reset_and_its_device_end_still_comes()
        {
            // GA22-7000-4 page 195: "Mechanical motion not involving the use of the control
            // unit, such as rewinding magnetic tape ... proceeds to the normal stopping point
            // ... an interruption condition may be generated upon completing any mechanical
            // operation."
            WriteStandardTape();
            _rig.Ccw(0x7E00, S370TapeCommand.Rewind, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x7E00)), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(_rig.Drive.Busy, Is.True, "tape moving");

            _rig.Channels.IoSystemReset();

            Assert.That(_rig.Drive.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Assert.That(_rig.Drive.Busy, Is.True, "the rewind goes on");
            Assert.That(TapeTestRig.UnitStatus(_rig.WaitInterruption(tickNs: 100_000)), Is.EqualTo(0x04), "device end at the end of the rewind");
            Assert.That(_rig.Drive.AtLoadPoint, Is.True);
        }

        private void Rewind()
        {
            _rig.Ccw(0x7E00, S370TapeCommand.Rewind, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x7E00)), Is.EqualTo(TapeTestRig.ChannelEnd), "page 24: channel end in initial status");
            Assert.That(TapeTestRig.UnitStatus(_rig.WaitInterruption(tickNs: 100_000)), Is.EqualTo(0x04), "device end");
        }

        private void ForwardSpaceBlocks(int n)
        {
            for (int i = 0; i < n; i++)
            {
                _rig.Ccw(0x7E00, S370TapeCommand.ForwardSpaceBlock, 0, 0, 1);
                _rig.Run(0x7E00);
                _rig.WaitInterruption();
            }
        }
    }
}
