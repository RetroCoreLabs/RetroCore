//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// Diagnostic commands of the 2540 and 3211, reads to the 2540 punch, and card image
    /// (data mode 2) on the 3505 and 3525, through the real channel subsystem
    /// (GA24-3312-9 pages 16 and 26, GA24-3543-0 pages 12 and 16, GA21-9124-5 pages 8 and 72).
    /// </summary>
    [TestFixture]
    public sealed class S370UnitRecordDiagnosticTests
    {
        private const byte CeDe = UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd;
        private UnitRecordTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new UnitRecordTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Reader2540_diagnostic_check_read_sends_80_zero_check_bytes_and_moves_no_card()
        {
            _rig.Reader.LoadDeck(S370CardDeck.FromText("ONE\nTWO\nTHREE\nFOUR\n", S370CodePage.Default));
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            Fill(0x2000, 0xFF, 80);
            _rig.Ccw(0x100, 0xC6, 0x2000, UnitRecordTestRig.SLI, 80);
            ulong csw = _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x2000, 80), Is.EqualTo(new byte[80]), "page 26: no check plane bit set");
            Assert.That(_rig.Reader.Busy, Is.False, "no card moved");
        }

        [Test]
        public void Punch2540_read_no_feed_returns_the_card_just_written_and_a_second_is_unusual_sequence()
        {
            StartPunch();
            Ebcdic(0x1000, "PUNCHED");
            _rig.Ccw(0x100, S370CardPunch2540.CommandWriteP1, 0x1000, (byte)(UnitRecordTestRig.CC | UnitRecordTestRig.SLI), 7);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            _rig.Run(UnitRecordTestRig.PunchAddress, 0x100);

            // Page 16: write (BB) then read and no feed (AB) reads "that same data back".
            _rig.Ccw(0x100, S370CardPunch2540.CommandReadNoFeed, 0x2000, 0, 80);
            ulong csw = _rig.Run(UnitRecordTestRig.PunchAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe), "channel end and device end together");
            Assert.That(_rig.Slice(0x2000, 7), Is.EqualTo(_rig.Slice(0x1000, 7)));
            Assert.That(_rig.Memory[0x2007], Is.EqualTo(0x40), "blank filled");
            Assert.That(_rig.Punch.PunchedCards.Count, Is.EqualTo(1), "no card fed");

            // Page 16 Sequence item 2: the command following itself gives unit check with channel end.
            csw = _rig.Run(UnitRecordTestRig.PunchAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe | UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.PunchAddress, 1)[0], Is.EqualTo(S370CardPunch2540.SenseUnusualCommandSequence));
        }

        [Test]
        public void Punch2540_diagnostic_check_read_sends_zero_check_bytes()
        {
            StartPunch();
            Fill(0x2000, 0xFF, 80);
            _rig.Ccw(0x100, S370CardPunch2540.CommandDiagnosticCheckRead, 0x2000, UnitRecordTestRig.SLI, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x2000, 80), Is.EqualTo(new byte[80]));
        }

        [Test]
        public void Punch2540_diagnostic_write_without_a_paired_reader_is_taken()
        {
            StartPunch();
            _rig.Ccw(0x100, 0x25, 0x1000, UnitRecordTestRig.SLI, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(CeDe));
        }

        [Test]
        public void Punch2540_short_diagnostic_write_leaves_the_rest_without_punches()
        {
            _rig.Reader.LoadDeck(S370CardDeck.FromText("ONE\nTWO\nTHREE\nFOUR\n", S370CodePage.Default));
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            StartPunch();
            _rig.Punch.PairWith(_rig.Reader);
            _rig.Bytes(0x1000, 0x24, 0x00); // rows 12 and 1: the letter A
            _rig.Ccw(0x100, 0x25, 0x1000, UnitRecordTestRig.SLI, 2);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(CeDe));
            _rig.Ccw(0x100, S370CardReader2540.CommandReadNoFeed, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(0xC1));
            Assert.That(_rig.Memory[0x2001], Is.EqualTo(0x40));
            Assert.That(_rig.Memory[0x204F], Is.EqualTo(0x40));
        }

        [TestCase((byte)0xC2)]
        [TestCase((byte)0xD2)]
        public void Punch2540_read_before_any_write_sends_blank_columns(byte command)
        {
            StartPunch();
            _rig.Ccw(0x100, command, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(0x40));
            Assert.That(_rig.Memory[0x204F], Is.EqualTo(0x40));
        }

        [Test]
        public void Reader2540_compatibility_read_feeds_by_itself_after_6_ms()
        {
            StartReader("ONE\nTWO\n");
            Assert.That(UnitRecordTestRig.UnitStatus(Compatibility()), Is.EqualTo(CeDe));
            long sent = _rig.Now;
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(0xD6), "O");
            Assert.That(_rig.Reader.Busy, Is.False, "page 17 action 4: the 6 ms run");

            // Action 4a: a sense in the 6 ms is answered with attention.
            _rig.Ccw(0x880, 0x04, 0x900, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x880)), Is.EqualTo(0x80));

            while (!_rig.Reader.Busy) _rig.Tick(10_000);
            Assert.That(_rig.Now - sent, Is.EqualTo(S370CardReader2540.CompatibilityTimeoutNanoseconds).Within(20_000));
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.ReaderAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Reader.CardsStacked(0), Is.EqualTo(1), "action 7: stacker R1");

            // Sequence: a feed after the automatic feed is rejected.
            _rig.Ccw(0x100, S370CardReader2540.CommandFeedR1, 0, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.ReaderAddress, 1)[0], Is.EqualTo(S370CardReader2540.SenseCommandReject));
        }

        [Test]
        public void Reader2540_feed_within_the_6_ms_of_a_compatibility_read_chooses_the_stacker()
        {
            StartReader("ONE\nTWO\n");
            Compatibility();
            _rig.Ccw(0x100, 0x63, 0, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd), "action 6b");
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.ReaderAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            _rig.Tick(10_000_000);
            Assert.That(_rig.Reader.CardsStacked(0), Is.EqualTo(0));
            Assert.That(_rig.Reader.CardsStacked(1), Is.EqualTo(1), "R2, and no automatic feed");
            Assert.That(_rig.Reader.Busy, Is.False);
        }

        [Test]
        public void Reader2540_last_card_by_compatibility_read_has_unit_exception_at_channel_end()
        {
            StartReader("ONE\n");
            Assert.That(UnitRecordTestRig.UnitStatus(Compatibility()), Is.EqualTo(CeDe | UnitRecordTestRig.UnitException));
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.ReaderAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Reader.Ready, Is.False);
            Assert.That(_rig.Reader.EndOfFile, Is.False);
        }

        [Test]
        public void Printer1403_diagnostic_write_prints_nothing_and_diagnostic_read_returns_the_buffer()
        {
            _rig.Printer.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Printer1403Address);
            Ebcdic(0x1000, "DIAG");
            _rig.Ccw(0x100, 0x05, 0x1000, UnitRecordTestRig.SLI, 4);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer1403Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long loaded = _rig.Now;
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Printer1403Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Now - loaded, Is.EqualTo(_rig.Printer.ScanNanoseconds).Within(20_000));
            Assert.That(_rig.Printer.Output.Text, Is.EqualTo(string.Empty));
            _rig.Ccw(0x100, 0x02, 0x2000, 0, 132);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer1403Address, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x2000, 4), Is.EqualTo(_rig.Slice(0x1000, 4)));
            Assert.That(_rig.Memory[0x2004], Is.EqualTo(0x40));
        }

        [Test]
        public void Printer1403_skip_to_a_channel_with_no_hole_makes_the_printer_not_ready()
        {
            _rig.Printer.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Printer1403Address);
            _rig.Printer.Tape = new S370FormsControl(66, false);
            _rig.Ccw(0x100, 0x8B, 0, UnitRecordTestRig.SLI, 1);
            _rig.Run(UnitRecordTestRig.Printer1403Address, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Printer1403Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd | UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Printer.Ready, Is.False);
            Assert.That(_rig.Sense(UnitRecordTestRig.Printer1403Address, 1)[0], Is.EqualTo(S370Printer1403.SenseInterventionRequired));
        }

        [Test]
        public void Printer3211_check_read_after_printing_shows_print_line_complete_except_where_not_on_the_train()
        {
            Start3211();
            LoadUcsbWith(0xC1);

            // "AB": A is on the train, B is not (no compare), the rest blank.
            Ebcdic(0x1000, "AB");
            _rig.Ccw(0x100, 0x09, 0x1000, (byte)(UnitRecordTestRig.CC | UnitRecordTestRig.SLI), 2);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            _rig.Run(UnitRecordTestRig.Printer3211Address, 0x100);

            _rig.Ccw(0x100, S370Printer3211.CommandCheckRead, 0x2000, 0, S370Printer3211.BufferSize);
            ulong csw = _rig.Run(UnitRecordTestRig.Printer3211Address, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(S370Printer3211.CheckPrintLineComplete), "compare completed");
            Assert.That(_rig.Memory[0x2001], Is.EqualTo(0), "no compare for a code not on the train");
            Assert.That(_rig.Memory[0x2002], Is.EqualTo(S370Printer3211.CheckPrintLineComplete), "blank");
        }

        [Test]
        public void Printer3211_diagnostic_write_loads_the_plb_without_printing()
        {
            Start3211();
            Ebcdic(0x1000, "DIAG");
            _rig.Ccw(0x100, S370Printer3211.CommandDiagnosticWrite, 0x1000, UnitRecordTestRig.SLI, 4);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Printer3211.Output.Text, Is.EqualTo(string.Empty), "no printing");

            // Page 16: "Diagnostic write can be followed by a read PLB command for verification".
            _rig.Ccw(0x100, S370Printer3211.CommandReadPlb, 0x2000, UnitRecordTestRig.SLI, 4);
            _rig.Run(UnitRecordTestRig.Printer3211Address, 0x100);
            Assert.That(_rig.Slice(0x2000, 4), Is.EqualTo(_rig.Slice(0x1000, 4)));

            // No compare was made: the four characters show no print line complete, blanks do.
            _rig.Ccw(0x100, S370Printer3211.CommandCheckRead, 0x2100, UnitRecordTestRig.SLI, 5);
            _rig.Run(UnitRecordTestRig.Printer3211Address, 0x100);
            Assert.That(_rig.Slice(0x2100, 5), Is.EqualTo(new byte[] { 0, 0, 0, 0, S370Printer3211.CheckPrintLineComplete }));
        }

        [Test]
        public void Printer3211_check_read_after_a_diagnostic_gate_sends_the_forms_control_address()
        {
            Start3211();
            _rig.Ccw(0x100, 0x13, 0, UnitRecordTestRig.SLI, 1); // space 2 immediate: line 1 -> 3
            _rig.Run(UnitRecordTestRig.Printer3211Address, 0x100);
            _rig.WaitInterruption(UnitRecordTestRig.Printer3211Address);

            _rig.Ccw(0x100, S370Printer3211.CommandDiagnosticGate, 0, (byte)(UnitRecordTestRig.CC | UnitRecordTestRig.SLI), 1);
            _rig.Ccw(0x108, S370Printer3211.CommandCheckRead, 0x2000, UnitRecordTestRig.SLI, 1);
            ulong csw = _rig.Run(UnitRecordTestRig.Printer3211Address, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(3));
        }

        [Test]
        public void Printer3211_write_after_a_diagnostic_gate_prints_and_skip_to_channel_0_ends_at_once()
        {
            Start3211();
            _rig.Ccw(0x100, S370Printer3211.CommandDiagnosticGate, 0, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe), "page 12: immediate");
            _rig.Ccw(0x100, 0x09, 0x1000, UnitRecordTestRig.SLI, 1);
            Ebcdic(0x1000, "G");
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)) & UnitRecordTestRig.ChannelEnd, Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            _rig.WaitInterruption(UnitRecordTestRig.Printer3211Address);
            Assert.That(_rig.Printer3211.Output.Text, Does.Contain("G"));

            _rig.Ccw(0x100, 0x83, 0, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe));
        }

        [Test]
        public void Reader3505_data_mode_2_reads_the_160_byte_card_image()
        {
            string path = Path.Combine(_rig.Folder, "deck.img");
            byte[] image = new byte[160];
            for (int i = 0; i < 160; i++)
            {
                image[i] = (byte)(i & 0x3F);
            }

            File.WriteAllBytes(path, image);
            _rig.Reader3505.LoadCardImageFile(path);
            _rig.Reader3505.PressEndOfFile();
            _rig.Reader3505.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Reader3505Address);

            // Read only (stacker bits 11, X'C2') with the data mode 2 bit (X'08'): X'CA'.
            _rig.Ccw(0x100, 0xCA, 0x2000, 0, 160);
            ulong csw = _rig.Run(UnitRecordTestRig.Reader3505Address, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe));
            Assert.That(UnitRecordTestRig.ChannelStatus(csw), Is.EqualTo(0), "exactly 160 bytes");
            Assert.That(_rig.Slice(0x2000, 160), Is.EqualTo(image));
        }

        [Test]
        public void Card_image_file_with_bits_0_or_1_set_is_refused()
        {
            string path = Path.Combine(_rig.Folder, "bad.img");
            byte[] image = new byte[160];
            image[3] = 0x40;
            File.WriteAllBytes(path, image);
            Assert.Throws<InvalidDataException>(() => S370CardDeck.FromCardImageFile(path));
        }

        [Test]
        public void Punch3525_data_mode_2_punches_a_card_image_with_bits_0_and_1_ignored_and_zero_fill()
        {
            string path = Path.Combine(_rig.Folder, "punch.img");
            _rig.Punch3525.AttachOutput(path, S370PunchOutputFormat.Binary);
            _rig.Punch3525.LoadBlankCards(10);
            _rig.Punch3525.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Punch3525Address);

            _rig.Bytes(0x1000, 0xFF, 0x01, 0xC2);
            _rig.Ccw(0x100, (byte)(S370CardPunch3525.CommandWrite | 0x20), 0x1000, UnitRecordTestRig.SLI, 3);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Punch3525Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            _rig.WaitInterruption(UnitRecordTestRig.Punch3525Address);
            _rig.Punch3525.DetachOutput();

            byte[] expected = new byte[160];
            expected[0] = 0x3F;
            expected[1] = 0x01;
            expected[2] = 0x02;
            Assert.That(_rig.Punch3525.PunchedCards[0], Is.EqualTo(expected));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(expected));
        }

        private void StartReader(string deck)
        {
            _rig.Reader.LoadDeck(S370CardDeck.FromText(deck, S370CodePage.Default));
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
        }

        private ulong Compatibility()
        {
            _rig.Ccw(0x100, 0xD2, 0x2000, 0, 80);
            return _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
        }

        private void StartPunch()
        {
            _rig.Punch.LoadBlankCards(10);
            _rig.Punch.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.PunchAddress);
        }

        private void Start3211()
        {
            _rig.Printer3211.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Printer3211Address);
        }

        private void LoadUcsbWith(byte code)
        {
            Fill(0x3000, code, S370Printer3211.UcsbSize);
            _rig.Ccw(0x100, S370Printer3211.CommandLoadUcsb, 0x3000, 0, S370Printer3211.UcsbSize);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Printer3211Address, 0x100)), Is.EqualTo(CeDe));
        }

        private void Fill(uint at, byte value, int n)
        {
            for (int i = 0; i < n; i++)
            {
                _rig.Memory[at + i] = value;
            }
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
