//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// The 2540 reader through the real channel subsystem (GA24-3312-9 pages 12-29).
    /// </summary>
    [TestFixture]
    public sealed class S370CardReader2540Tests
    {
        private const byte CeDe = UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd;
        private UnitRecordTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new UnitRecordTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Three_card_deck_reads_three_cards_then_unit_exception()
        {
            string path = Path.Combine(_rig.Folder, "deck.txt");
            File.WriteAllText(path, "//JOB1 JOB\n//STEP EXEC\n/*\n");
            _rig.Reader.LoadTextFile(path);
            _rig.Reader.PressEndOfFile();
            StartReader();

            string[] expected = { "//JOB1 JOB", "//STEP EXEC", "/*" };
            for (int card = 0; card < 3; card++)
            {
                ulong csw = ReadFeed(0x1000);
                Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(CeDe), "card " + (card + 1));
                Assert.That(Text(0x1000, 80), Is.EqualTo(expected[card].PadRight(80)), "card " + (card + 1));
            }

            // Page 14: the read after the last card has been stacked gets unit exception at
            // initial selection, and START I/O stores it (condition code 1).
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x1000, 0, 80);
            ulong end = _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(end), Is.EqualTo(UnitRecordTestRig.UnitException));
            Assert.That(_rig.Reader.CardsStacked(0), Is.EqualTo(3));
            Assert.That(_rig.Reader.EndOfFile, Is.False, "the end-of-file light goes off with the unit exception");
        }

        [Test]
        public void Read_with_no_deck_is_unit_check_intervention_required()
        {
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x1000, 0, 80);
            ulong csw = _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.UnitCheck), "unit check alone at initial selection");
            Assert.That(_rig.Sense(UnitRecordTestRig.ReaderAddress, 1)[0], Is.EqualTo(S370CardReader2540.SenseInterventionRequired));
        }

        [Test]
        public void Empty_hopper_without_end_of_file_stops_the_reader_until_more_cards_come()
        {
            _rig.Reader.LoadDeck(Cards(4, 0xC1));
            StartReader();

            // Run-in took cards 1-3; the first feed takes card 4, the last in the hopper, and the
            // ready light goes off (page 14).
            Assert.That(UnitRecordTestRig.UnitStatus(ReadFeed(0x1000)), Is.EqualTo(CeDe));
            Assert.That(_rig.Memory[0x1000], Is.EqualTo(0xC1));
            Assert.That(_rig.Reader.Ready, Is.False);
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));

            // A new deck in the hopper and the start key: ready again with device end.
            _rig.Reader.LoadDeck(Cards(2, 0xD1));
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.ReaderAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));

            byte[] firstColumns = new byte[5];
            for (int i = 0; i < 5; i++)
            {
                Assert.That(UnitRecordTestRig.UnitStatus(ReadFeed(0x1000)), Is.EqualTo(CeDe), "card " + (i + 2));
                firstColumns[i] = _rig.Memory[0x1000 + 1];
            }

            // Cards 2-4 of the first deck (column 2 = 0xC1 + card index) then the two new ones.
            Assert.That(firstColumns, Is.EqualTo(new byte[] { 0x01, 0x02, 0x03, 0x00, 0x01 }));
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitException));
        }

        [Test]
        public void Read_feed_gives_device_end_50_ms_after_channel_end_and_feeds_every_60_ms()
        {
            _rig.Reader.LoadDeck(Cards(6, 0xC1));
            _rig.Reader.PressEndOfFile();
            StartReader();

            // Without chaining the channel end comes first as its own interruption.
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x1000, 0, 80);
            ulong ce = _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(ce), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long ceAt = _rig.Now;
            ulong de = _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            Assert.That(UnitRecordTestRig.UnitStatus(de), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Now - ceAt, Is.InRange(49_980_000L, 50_020_000L), "page 29: 50 ms channel end to device end at 1000 cards per minute");

            // Back to back reads run at the card cycle, 60 ms (1000 cards per minute).
            long t0 = _rig.Now;
            ReadFeed(0x1000);
            ReadFeed(0x1000);
            long t2 = _rig.Now;
            ReadFeed(0x1000);
            Assert.That(_rig.Now - t2, Is.InRange(59_980_000L, 60_020_000L));
            Assert.That(t2 - t0, Is.GreaterThan(100_000_000L));
        }

        [Test]
        public void Two_reads_without_feed_give_unit_check_unusual_command_sequence()
        {
            _rig.Reader.LoadDeck(Cards(5, 0xC1));
            StartReader();
            _rig.Ccw(0x100, S370CardReader2540.CommandReadNoFeed, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(CeDe));
            ulong second = _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(second), Is.EqualTo(CeDe | UnitRecordTestRig.UnitCheck), "page 16: both executed, unit check with channel end of the second");
            Assert.That(_rig.Sense(UnitRecordTestRig.ReaderAddress, 1)[0], Is.EqualTo(S370CardReader2540.SenseUnusualCommandSequence));
        }

        [Test]
        public void Feed_as_first_command_after_run_in_is_command_reject()
        {
            _rig.Reader.LoadDeck(Cards(5, 0xC1));
            StartReader();
            _rig.Ccw(0x100, S370CardReader2540.CommandFeedR1, 0, 0, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.ReaderAddress, 1)[0], Is.EqualTo(S370CardReader2540.SenseCommandReject));
        }

        [Test]
        public void Write_to_the_reader_is_command_reject()
        {
            _rig.Reader.LoadDeck(Cards(5, 0xC1));
            StartReader();
            _rig.Ccw(0x100, 0x01, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.ReaderAddress, 1)[0], Is.EqualTo(S370CardReader2540.SenseCommandReject));
        }

        [Test]
        public void Binary_deck_is_read_byte_for_byte()
        {
            byte[] image = new byte[160];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = (byte)i;
            }

            string path = Path.Combine(_rig.Folder, "deck.bin");
            File.WriteAllBytes(path, image);
            _rig.Reader.LoadBinaryFile(path);
            _rig.Reader.PressEndOfFile();
            StartReader();
            ReadFeed(0x1000);
            ReadFeed(0x1100);
            Assert.That(_rig.Slice(0x1000, 80), Is.EqualTo(Sub(image, 0)));
            Assert.That(_rig.Slice(0x1100, 80), Is.EqualTo(Sub(image, 80)));
        }

        /// <summary>
        /// Start key, then take the not-ready-to-ready device end.
        /// </summary>
        private void StartReader()
        {
            _rig.Reader.PressStart();
            ulong csw = _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.DeviceEnd), "device end on becoming ready");
        }

        /// <summary>
        /// Read, feed, select stacker R1 chained to a no-op, so the ending CSW carries the feed's
        /// device end.
        /// </summary>
        private ulong ReadFeed(uint buffer)
        {
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, buffer, UnitRecordTestRig.CC, 80);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            return _rig.Run(UnitRecordTestRig.ReaderAddress, 0x100);
        }

        private string Text(uint at, int n)
        {
            char[] c = new char[n];
            for (int i = 0; i < n; i++)
            {
                c[i] = S370CodePage.Default.ToUnicode(_rig.Memory[at + i]);
            }

            return new string(c);
        }

        private static byte[][] Cards(int count, byte first)
        {
            byte[][] cards = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                cards[i] = new byte[80];
                cards[i][0] = first;
                cards[i][1] = (byte)i;
                for (int col = 2; col < 80; col++)
                {
                    cards[i][col] = 0x40;
                }
            }

            return cards;
        }

        private static byte[] Sub(byte[] a, int from)
        {
            byte[] r = new byte[80];
            System.Array.Copy(a, from, r, 0, 80);
            return r;
        }
    }
}
