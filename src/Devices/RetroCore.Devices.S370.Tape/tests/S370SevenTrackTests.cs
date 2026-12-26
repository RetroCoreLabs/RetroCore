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
    /// Seven-track operation of a 3420 Model 5 with the seven-track feature, through the real
    /// channel subsystem: Mode Set 1 (GA32-0021-1 Figure 6), translator, data converter and
    /// parity (A22-6866-4 pages 17-20).
    /// </summary>
    [TestFixture]
    public sealed class S370SevenTrackTests
    {
        private TapeTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new TapeTestRig(S370TapeProfile.Ibm3420SevenTrack(5));

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Translator_even_parity_writes_bcd_and_reads_back_ebcdic()
        {
            ModeSet(0x2B); // 200 BPI, even parity, converter off, translator on.
            Assert.That(_rig.Drive.Control.SevenTrackDensity, Is.EqualTo(200));
            Write(new byte[] { 0xC1, 0xF9, 0x40 });

            // A = B A 1 (3 ones, C on); 9 = 8 1 (2 ones); blank = substitute blank C-A.
            Assert.That(_rig.Image.ReadBlock(0), Is.EqualTo(new byte[] { 0x71, 0x09, 0x50 }));

            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_rig.Slice(0x2000, 3), Is.EqualTo(new byte[] { 0xC1, 0xF9, 0x40 }));
        }

        [Test]
        public void Converter_writes_four_characters_per_three_bytes_and_reads_them_back()
        {
            ModeSet(0x93); // 800 BPI, odd, converter on (the reset setting).
            byte[] data = { 0xFF, 0x00, 0xA5, 0x3C };
            Write(data);

            // 3 bytes -> 4 characters; the last byte -> 2 characters (A22-6866-4 page 20).
            Assert.That(_rig.Image.BlockLength(0), Is.EqualTo(6));
            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_rig.Slice(0x2000, 4), Is.EqualTo(data));
        }

        [Test]
        public void Converter_read_of_five_characters_gives_data_converter_check()
        {
            ModeSet(0x33); // odd, converter off, translator off: raw six-bit characters.
            Write(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 });
            Rewind();
            ModeSet(0x93);
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe | TapeTestRig.UnitCheck));

            // Four characters -> 3 bytes, the fifth -> one byte with bits 6-7 zero.
            Assert.That(_rig.Slice(0x2000, 4), Is.EqualTo(new byte[] { 0x04, 0x20, 0xC4, 0x14 }));
            Assert.That(_rig.Sense()[0] & 0x01, Is.EqualTo(0x01), "sense byte 0 bit 7 Data Converter Check");
        }

        [Test]
        public void Reading_odd_parity_tape_in_even_parity_is_a_data_check()
        {
            ModeSet(0x33);
            Write(new byte[] { 0x01, 0x02 });
            Rewind();
            ModeSet(0x23); // even parity.
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe | TapeTestRig.UnitCheck));
            byte[] sense = _rig.Sense();
            Assert.That(sense[0] & 0x08, Is.EqualTo(0x08), "Data Check");
            Assert.That(sense[3] & 0x80, Is.EqualTo(0x80), "R/W VRC");
        }

        [Test]
        public void Read_backward_overrides_the_converter()
        {
            ModeSet(0x33);
            Write(new byte[] { 0x01, 0x02, 0x03 });
            ModeSet(0x93);
            _rig.Ccw(0x100, S370TapeCommand.ReadBackward, 0x2002, 0, 3);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_rig.Slice(0x2000, 3), Is.EqualTo(new byte[] { 0x01, 0x02, 0x03 }));
        }

        [Test]
        public void Translator_writing_a_byte_not_on_the_chart_records_its_low_order_bits()
        {
            ModeSet(0x3B);
            _rig.Bytes(0x1000, new byte[] { 0x41 });
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "Figure 18 note 2: not specified");
            Assert.That(_rig.Image.ReadBlock(0)[0] & 0x3F, Is.EqualTo(0x01));
        }

        [Test]
        public void Diagnostic_mode_set_drops_the_C_bits_of_a_seven_track_write()
        {
            // GA32-0021-1 page 27: "In seven-track NRZI mode, no bits are written in track C."
            ModeSet(0x33);
            _rig.Bytes(0x1000, new byte[] { 0x03, 0x01 });
            _rig.Ccw(0x100, S370TapeCommand.DiagnosticModeSet, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            _rig.Ccw(0x108, S370TapeCommand.Write, 0x1000, 0, 2);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck));
            byte[] sense = _rig.Sense();
            Assert.That(sense[0] & 0x08, Is.EqualTo(0x08), "data check");
            Assert.That(sense[3] & 0x08, Is.EqualTo(0x08), "page 42: incorrect parity during a write");
            Assert.That(_rig.Image.ReadBlock(0), Is.EqualTo(new byte[] { 0x03, 0x01 }), "odd parity of 03 needs C");
        }

        [Test]
        public void Request_track_in_error_takes_its_byte_whatever_came_before()
        {
            ModeSet(0x33);
            _rig.Ccw(0x100, S370TapeCommand.RequestTrackInError, 0x1000, 0, 1);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe), "GA32-0021-1 page 24");
            Assert.That(TapeTestRig.Residual(csw), Is.EqualTo(0));
        }

        [Test]
        public void Sense_shows_a_seven_track_unit_on_a_seven_track_control()
        {
            byte[] s = _rig.Sense();
            Assert.That(s[1] & 0x10, Is.EqualTo(0x10), "byte 1 bit 3 Seven Track");
            Assert.That(s[6], Is.EqualTo(0x50 | 0x04), "byte 6: seven-track unit, bit 3 on, Model 5");
            Assert.That(s[13] & 0xC0, Is.EqualTo(0x40), "byte 13: 7-Track NRZI feature");
        }

        [Test]
        public void Every_bcd_character_reads_back_to_the_code_that_wrote_it()
        {
            int count = 0;
            for (int e = 0; e < 256; e++)
            {
                if (!S370SevenTrackCode.IsTranslatable((byte)e)) continue;
                count++;
                byte bcd = S370SevenTrackCode.ToBcd((byte)e);
                Assert.That(S370SevenTrackCode.FromBcd(bcd, evenParity: false), Is.EqualTo((byte)e), "X'" + e.ToString("X2") + "'");
            }

            Assert.That(count, Is.EqualTo(64));
        }

        private void ModeSet(byte command)
        {
            _rig.Ccw(0x100, command, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
        }

        private void Write(byte[] data)
        {
            _rig.Bytes(0x1000, data);
            _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, 0, (ushort)data.Length);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
        }

        private void Rewind()
        {
            _rig.Ccw(0x7E00, S370TapeCommand.Rewind, 0, 0, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x7E00)), Is.EqualTo(TapeTestRig.ChannelEnd));
            Assert.That(TapeTestRig.UnitStatus(_rig.WaitInterruption(tickNs: 100_000)), Is.EqualTo(0x04), "device end");
        }
    }
}
