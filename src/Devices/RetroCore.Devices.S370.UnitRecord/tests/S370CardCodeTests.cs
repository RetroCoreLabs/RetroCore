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
    /// The card code table (GX20-1850-3 panels 9-12) and its use by the readers and punches
    /// through the real channel subsystem.
    /// </summary>
    [TestFixture]
    public sealed class S370CardCodeTests
    {
        private const byte CeDe = UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd;
        private UnitRecordTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new UnitRecordTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void All_256_codes_round_trip_through_their_holes()
        {
            for (int code = 0; code < 256; code++)
            {
                ushort holes = S370CardCode.ToHoles((byte)code);
                Assert.That(S370CardCode.TryFromHoles(holes, out byte back), Is.True, "X'" + code.ToString("X2") + "'");
                Assert.That(back, Is.EqualTo((byte)code), "X'" + code.ToString("X2") + "'");
            }
        }

        [Test]
        public void Every_valid_pattern_is_one_code_and_every_invalid_one_is_none()
        {
            // GA24-3312-9 page 9: valid = at most one punch in rows 1-7 (0x100 down to 0x004).
            int valid = 0;
            for (int holes = 0; holes < 4096; holes++)
            {
                int ones = 0;
                for (int bit = 0x004; bit <= 0x100; bit <<= 1)
                {
                    if ((holes & bit) != 0)
                    {
                        ones++;
                    }
                }

                bool ok = S370CardCode.TryFromHoles(holes, out _);
                Assert.That(ok, Is.EqualTo(ones <= 1), "holes 0x" + holes.ToString("X3"));
                if (ok)
                {
                    valid++;
                }
            }

            Assert.That(valid, Is.EqualTo(256));
        }

        [TestCase(0x00, "12-0-1-8-9")]
        [TestCase(0x40, "no punches")]
        [TestCase(0x50, "12")]
        [TestCase(0x60, "11")]
        [TestCase(0x61, "0-1")]
        [TestCase(0x6A, "12-11")]
        [TestCase(0x70, "12-11-0")]
        [TestCase(0xC1, "12-1")]
        [TestCase(0xD0, "11-0")]
        [TestCase(0xE0, "0-2-8")]
        [TestCase(0xE1, "11-0-1-9")]
        [TestCase(0xF0, "0")]
        [TestCase(0xFF, "12-11-0-7-8-9")]
        public void Spot_values_as_printed_on_the_reference_summary(int code, string printed)
        {
            Assert.That(S370CardCode.CardCodeName((byte)code), Is.EqualTo(printed));
        }

        [Test]
        public void Letter_A_is_rows_12_and_1_in_the_card_image_layout()
        {
            byte[] card = new byte[80];
            for (int i = 0; i < 80; i++)
            {
                card[i] = 0x40;
            }

            card[0] = 0xC1;
            byte[] image = S370CardCode.ToCardImage(card);

            // Odd byte rows 12,11,0,1,2,3 in bits 2-7: 12 and 1 = 0x20 | 0x04.
            Assert.That(image[0], Is.EqualTo(0x24));
            Assert.That(image[1], Is.EqualTo(0x00));
            Assert.That(image[2], Is.EqualTo(0x00));
        }

        [Test]
        public void Reader3505_data_mode_2_read_of_an_ebcdic_card_sends_its_holes()
        {
            _rig.Reader3505.LoadDeck(S370CardDeck.FromText("A9\n", S370CodePage.Default));
            _rig.Reader3505.PressEndOfFile();
            _rig.Reader3505.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Reader3505Address);
            _rig.Ccw(0x100, 0xCA, 0x2000, 0, 160);
            ulong csw = _rig.Run(UnitRecordTestRig.Reader3505Address, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe));
            byte[] got = _rig.Slice(0x2000, 6);

            // A = 12-1 (0x24, 0x00); 9 = row 9 (0x00, 0x01); blank = no punches.
            Assert.That(got, Is.EqualTo(new byte[] { 0x24, 0x00, 0x00, 0x01, 0x00, 0x00 }));
        }

        [Test]
        public void Reader3505_data_mode_1_read_of_a_card_image_sends_ebcdic()
        {
            byte[] card = S370CardDeck.FromText("HELLO", S370CodePage.Default)[0];
            string path = Path.Combine(_rig.Folder, "deck.img");
            File.WriteAllBytes(path, S370CardCode.ToCardImage(card));
            _rig.Reader3505.LoadCardImageFile(path);
            _rig.Reader3505.PressEndOfFile();
            _rig.Reader3505.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Reader3505Address);
            _rig.Ccw(0x100, S370CardReader3505.CommandReadOnly, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x2000, 80), Is.EqualTo(card));
        }

        [Test]
        public void Reader3505_invalid_card_code_in_data_mode_1_gives_data_check()
        {
            byte[] image = new byte[160];
            image[1] = 0x30; // rows 4 and 5: two punches in rows 1-7.
            string path = Path.Combine(_rig.Folder, "bad.img");
            File.WriteAllBytes(path, image);
            _rig.Reader3505.LoadCardImageFile(path);
            _rig.Reader3505.PressEndOfFile();
            _rig.Reader3505.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Reader3505Address);
            _rig.Ccw(0x100, S370CardReader3505.CommandReadOnly, 0x2000, 0, 80);
            // Page 93: data check at channel end; X'00' for the column (chosen).
            _rig.Memory[0x2000] = 0xFF;
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(CeDe | UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(0));
            Assert.That(_rig.Memory[0x2001], Is.EqualTo(0x40), "the other columns are read");
            Assert.That(_rig.Sense(UnitRecordTestRig.Reader3505Address, 4)[0], Is.EqualTo(S370CardReader3505.Sense0DataCheck));
        }

        [Test]
        public void Reader2540_invalid_card_code_gives_data_check()
        {
            byte[] image = new byte[160];
            image[1] = 0x30; // rows 4 and 5: two punches in rows 1-7.
            string path = Path.Combine(_rig.Folder, "bad2540.img");
            File.WriteAllBytes(path, image);
            _rig.Reader.LoadCardImageFile(path);
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            _rig.Memory[0x2000] = 0xFF;
            _rig.Ccw(0x100, S370CardReader2540.CommandReadNoFeed, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(CeDe | UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(0));
            Assert.That(_rig.Memory[0x2001], Is.EqualTo(0x40));
            Assert.That(_rig.Sense(UnitRecordTestRig.ReaderAddress, 1)[0], Is.EqualTo(S370CardReader2540.SenseDataCheck));
        }

        [Test]
        public void Reader2540_reads_a_card_image_card_in_data_mode_1()
        {
            byte[] card = S370CardDeck.FromText("JOB CARD", S370CodePage.Default)[0];
            string path = Path.Combine(_rig.Folder, "deck.img");
            File.WriteAllBytes(path, S370CardCode.ToCardImage(card));
            _rig.Reader.LoadCardImageFile(path);
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            _rig.Ccw(0x100, S370CardReader2540.CommandReadNoFeed, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x2000, 80), Is.EqualTo(card));
        }

        [Test]
        public void Punch3525_data_mode_2_card_goes_to_a_text_file_through_the_card_code()
        {
            string path = Path.Combine(_rig.Folder, "punch.txt");
            _rig.Punch3525.AttachOutput(path, S370PunchOutputFormat.Text);
            _rig.Punch3525.LoadBlankCards(10);
            _rig.Punch3525.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Punch3525Address);

            // "OK": O = 11-6 (0x10 | ... ) built from the table, then blanks (no punches).
            byte[] card = S370CardDeck.FromText("OK", S370CodePage.Default)[0];
            byte[] image = S370CardCode.ToCardImage(card);
            _rig.Bytes(0x1000, image);
            _rig.Ccw(0x100, (byte)(S370CardPunch3525.CommandWrite | 0x20), 0x1000, 0, 160);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Punch3525Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            _rig.WaitInterruption(UnitRecordTestRig.Punch3525Address);
            _rig.Punch3525.DetachOutput();
            Assert.That(File.ReadAllText(path), Is.EqualTo("OK\n"));
        }
        [Test]
        public void Punch2540_diagnostic_write_reads_back_through_the_read_translator()
        {
            // GA24-3312-9 page 26: six-bit bytes past the punch translator into the reader
            // buffer; "A normal read command allows the data written on diagnostic write to be
            // transferred back to the CPU for analysis."
            _rig.Punch.PairWith(_rig.Reader);
            _rig.Punch.LoadBlankCards(5);
            _rig.Punch.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.PunchAddress);
            _rig.Reader.LoadDeck(S370CardDeck.FromText("OLD CARD\nNEXT\n",S370CodePage.Default));
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);

            byte[] card = S370CardDeck.FromText("DIAG 123", S370CodePage.Default)[0];
            byte[] image = S370CardCode.ToCardImage(card);
            for (int i = 0; i < image.Length; i++)
            {
                image[i] |= 0xC0; // bits 0 and 1 are ignored (page 21).
            }

            _rig.Bytes(0x1000, image);
            _rig.Ccw(0x100, 0x25, 0x1000, 0, 160);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Punch.PunchedCards.Count, Is.EqualTo(0), "no card moves");

            _rig.Ccw(0x100, S370CardReader2540.CommandReadNoFeed, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(CeDe));
            Assert.That(_rig.Slice(0x2000, 80), Is.EqualTo(card));
        }

        [Test]
        public void Punch2540_diagnostic_write_while_the_reader_is_busy_is_command_reject()
        {
            _rig.Punch.PairWith(_rig.Reader);
            _rig.Punch.LoadBlankCards(5);
            _rig.Punch.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.PunchAddress);
            _rig.Reader.LoadDeck(S370CardDeck.FromText("A\nB\nC\n",S370CodePage.Default));
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x2000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            Assert.That(_rig.Reader.Busy, Is.True);

            _rig.Ccw(0x100, 0x25, 0x1000, 0, 160);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Punch.Sense & S370CardPunch2540.SenseCommandReject, Is.Not.EqualTo(0));
        }
    }
}
