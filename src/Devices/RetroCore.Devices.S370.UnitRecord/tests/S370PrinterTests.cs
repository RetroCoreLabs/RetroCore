//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// The 1403 (GA24-3312-9 pages 30-41, 58.1) and the 3211 (GA24-3543-0) through the real
    /// channel subsystem.
    /// </summary>
    [TestFixture]
    public sealed class S370PrinterTests
    {
        private const byte CeDe = UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd;
        private UnitRecordTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new UnitRecordTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Printer1403_prints_lines_with_spacing_and_skip_to_the_host_file()
        {
            string path = Path.Combine(_rig.Folder, "print.txt");
            _rig.Printer.Output.Attach(path);
            Start(UnitRecordTestRig.Printer1403Address, true);

            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0x09, "LINE 1")), Is.EqualTo(CeDe));
            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0x11, "LINE 2")), Is.EqualTo(CeDe));
            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0x89, "LINE 3")), Is.EqualTo(CeDe));
            Assert.That(_rig.Printer.Tape.Line, Is.EqualTo(1), "skip to channel 1 = line 1 of the next form");
            _rig.Printer.Output.Detach();

            // Line 1, one LF; line 2, two LF; line 3 on line 4, skip: LF to line 66 then FF.
            var sb = new StringBuilder();
            sb.Append("LINE 1\nLINE 2\n\nLINE 3");
            sb.Append('\n', 62);
            sb.Append('\f');
            Assert.That(File.ReadAllText(path), Is.EqualTo(sb.ToString()));
        }

        [Test]
        public void Printer1403_write_without_space_then_write_overprints()
        {
            Start(UnitRecordTestRig.Printer1403Address, true);
            Print(UnitRecordTestRig.Printer1403Address, 0x01, "ABC");
            Print(UnitRecordTestRig.Printer1403Address, 0x09, "___");
            Assert.That(_rig.Printer.Output.Text, Is.EqualTo("ABC\r___\n"));
        }

        [Test]
        public void Printer1403_space_onto_channel_12_gives_unit_exception_and_skip_does_not()
        {
            Start(UnitRecordTestRig.Printer1403Address, true);
            _rig.Printer.Tape.Line = 59;
            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0x09, "X")), Is.EqualTo(UnitRecordTestRig.DeviceEnd | UnitRecordTestRig.UnitException), "chained: the device end ends the chain without channel end (GA22-7000-4 page 214)");

            // A skip to channel 12 from line 1 lands on it without unit exception (page 36).
            _rig.Printer.Tape.Line = 1;
            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0xE1, "Y")), Is.EqualTo(CeDe));
            Assert.That(_rig.Printer.Tape.Line, Is.EqualTo(60));
        }

        [Test]
        public void Printer1403_space_onto_channel_9_gives_unit_check_and_sense_bit_7()
        {
            var tape = S370FormsControl.Standard66();
            tape.SetChannel(3, 9);
            _rig.Printer.Tape = tape;
            Start(UnitRecordTestRig.Printer1403Address, true);
            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0x11, "X")), Is.EqualTo(UnitRecordTestRig.DeviceEnd | UnitRecordTestRig.UnitCheck), "chained: the device end ends the chain without channel end (GA22-7000-4 page 214)");
            Assert.That(_rig.Sense(UnitRecordTestRig.Printer1403Address, 1)[0], Is.EqualTo(S370Printer1403.SenseChannel9));
        }

        [Test]
        public void Printer1403_skip_immediate_to_the_channel_already_reached_does_not_move()
        {
            Start(UnitRecordTestRig.Printer1403Address, true);

            // Paper at line 1 = channel 1, no write since: no motion (page 35).
            _rig.Ccw(0x100, S370Printer1403.CommandSkip1Immediate, 0, UnitRecordTestRig.CC, 1);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer1403Address, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Printer.Tape.Line, Is.EqualTo(1));
            Assert.That(_rig.Printer.Output.Text, Is.EqualTo(string.Empty));

            // After a write without spacing the same command skips a whole form.
            Print(UnitRecordTestRig.Printer1403Address, 0x01, "TITLE");
            _rig.Ccw(0x100, S370Printer1403.CommandSkip1Immediate, 0, UnitRecordTestRig.CC, 1);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            _rig.Run(UnitRecordTestRig.Printer1403Address, 0x100);
            Assert.That(_rig.Printer.Output.Text, Is.EqualTo("TITLE" + new string('\n', 65) + "\f"));
        }

        [Test]
        public void Printer1403_write_and_space_timing_follows_page_58_1()
        {
            Start(UnitRecordTestRig.Printer1403Address, true);
            Ebcdic(0x1000, "T");

            // Write and space 1 on a 1403-N1: 35.7 ms print + 6 ms motion - 2.9 ms = 38.8 ms.
            _rig.Ccw(0x100, S370Printer1403.CommandWriteSpace1, 0x1000, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer1403Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long ceAt = _rig.Now;
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Printer1403Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Now - ceAt, Is.InRange(38_780_000L, 38_820_000L));

            // The next write waits for the 15.7 ms settling: channel end at once, device end
            // 15.7 + 38.8 ms after the previous device end.
            long deAt = _rig.Now;
            _rig.Run(UnitRecordTestRig.Printer1403Address, 0x100);
            _rig.WaitInterruption(UnitRecordTestRig.Printer1403Address);
            Assert.That(_rig.Now - deAt, Is.InRange(54_480_000L, 54_530_000L));
        }

        [Test]
        public void Printer1403_not_ready_is_intervention_required_and_ucs_load_is_command_reject()
        {
            Assert.That(UnitRecordTestRig.UnitStatus(Print(UnitRecordTestRig.Printer1403Address, 0x09, "X")), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.Printer1403Address, 1)[0], Is.EqualTo(S370Printer1403.SenseInterventionRequired));

            Start(UnitRecordTestRig.Printer1403Address, true);
            _rig.Ccw(0x100, 0xFB, 0x1000, 0, 240);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer1403Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.Printer1403Address, 1)[0], Is.EqualTo(S370Printer1403.SenseCommandReject));
        }

        [Test]
        public void Printer3211_load_fcb_then_print_with_skips_to_its_channels()
        {
            Start(UnitRecordTestRig.Printer3211Address, false);

            // A 10-line form: channel 1 on line 1, channel 2 on line 5, channel 12 on line 8, end
            // flag on line 10.
            _rig.Bytes(0x1000, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x0C, 0x00, 0x10);
            _rig.Ccw(0x100, S370Printer3211.CommandLoadFcb, 0x1000, UnitRecordTestRig.SLI, 10);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Printer3211.Fcb.Length, Is.EqualTo(10));

            Print(UnitRecordTestRig.Printer3211Address, 0x91, "HEAD");      // write, skip to channel 2
            Print(UnitRecordTestRig.Printer3211Address, 0x09, "BODY");      // write, space 1 (line 6)
            ulong csw = Print(UnitRecordTestRig.Printer3211Address, 0x11, "MORE"); // space 2 onto line 8 = channel 12
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.DeviceEnd | UnitRecordTestRig.UnitException), "chained: the device end ends the chain without channel end (GA22-7000-4 page 214)");
            Print(UnitRecordTestRig.Printer3211Address, 0x89, "LAST");      // skip to channel 1
            Assert.That(_rig.Printer3211.Output.Text, Is.EqualTo("HEAD\n\n\n\nBODY\nMORE\n\nLAST\n\n\f"));
        }

        [Test]
        public void Printer3211_fcb_without_end_flag_is_load_check()
        {
            Start(UnitRecordTestRig.Printer3211Address, false);
            _rig.Bytes(0x1000, 0x01, 0x00, 0x02);
            _rig.Ccw(0x100, S370Printer3211.CommandLoadFcb, 0x1000, UnitRecordTestRig.SLI, 3);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe | UnitRecordTestRig.UnitCheck), "unchained: channel end, device end and unit check together");
            byte[] sense = _rig.Sense(UnitRecordTestRig.Printer3211Address, 6);
            Assert.That(sense[0], Is.EqualTo(S370Printer3211.Sense0LoadCheck));
            Assert.That(_rig.Printer3211.Fcb.Length, Is.EqualTo(66), "the old FCB is kept");
        }

        [Test]
        public void Printer3211_skip_to_a_channel_not_in_the_fcb_is_data_check_line_position()
        {
            Start(UnitRecordTestRig.Printer3211Address, false);
            ulong csw = Print(UnitRecordTestRig.Printer3211Address, 0xA1, "X"); // skip to channel 5, not in the standard FCB
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.DeviceEnd | UnitRecordTestRig.UnitCheck), "chained: the device end ends the chain without channel end (GA22-7000-4 page 214)");
            byte[] sense = _rig.Sense(UnitRecordTestRig.Printer3211Address, 6);
            Assert.That(sense[0], Is.EqualTo(S370Printer3211.Sense0DataCheck));
            Assert.That(sense[1], Is.EqualTo(S370Printer3211.Sense1LinePosition));
            Assert.That(_rig.Printer3211.Fcb.Line, Is.EqualTo(1), "halted at the second occurrence of FCB address 1");
        }

        [Test]
        public void Printer3211_write_and_space_1_takes_21_25_ms_print_plus_8_75_ms_carriage()
        {
            Start(UnitRecordTestRig.Printer3211Address, false);
            Ebcdic(0x1000, "T");
            _rig.Ccw(0x100, 0x09, 0x1000, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long ceAt = _rig.Now;
            _rig.WaitInterruption(UnitRecordTestRig.Printer3211Address);
            Assert.That(_rig.Now - ceAt, Is.InRange(29_980_000L, 30_020_000L), "2000 lines per minute single spaced");
        }

        [Test]
        public void Printer3211_unprintable_code_after_load_ucsb_is_data_check_print_check()
        {
            Start(UnitRecordTestRig.Printer3211Address, false);

            // A UCSB of only "A" (0xC1) repeated.
            for (uint i = 0; i < 432; i++)
            {
                _rig.Memory[0x2000 + i] = 0xC1;
            }

            _rig.Ccw(0x100, S370Printer3211.CommandLoadUcsb, 0x2000, 0, 432);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe));

            ulong csw = Print(UnitRecordTestRig.Printer3211Address, 0x09, "AB");
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.DeviceEnd | UnitRecordTestRig.UnitCheck), "chained: the device end ends the chain without channel end (GA22-7000-4 page 214)");
            byte[] sense = _rig.Sense(UnitRecordTestRig.Printer3211Address, 6);
            Assert.That(sense[0], Is.EqualTo(S370Printer3211.Sense0DataCheck));
            Assert.That(sense[1], Is.EqualTo(S370Printer3211.Sense1PrintCheck));
            Assert.That(_rig.Printer3211.Output.Text, Is.EqualTo("A\n"), "the unprintable B is not printed");
        }

        private void Start(ushort address, bool is1403)
        {
            if (is1403)
            {
                _rig.Printer.PressStart();
            }
            else
            {
                _rig.Printer3211.PressStart();
            }

            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
        }

        /// <summary>
        /// One write command (SLI on) chained to a no-op, so the CSW carries the device end.
        /// </summary>
        private ulong Print(ushort address, byte command, string text)
        {
            Ebcdic(0x1000, text);
            _rig.Ccw(0x100, command, 0x1000, (byte)(UnitRecordTestRig.CC | UnitRecordTestRig.SLI), (ushort)text.Length);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            return _rig.Run(address, 0x100);
        }

        private void Ebcdic(uint at, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                Assert.That(S370CodePage.Default.TryFromUnicode(s[i], out byte e), Is.True);
                _rig.Memory[at + i] = e;
            }
        }
    }
}
