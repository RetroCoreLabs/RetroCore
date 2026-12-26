//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// The 3505 reader and the 3525 punch through the real channel subsystem (GA21-9124-5).
    /// </summary>
    [TestFixture]
    public sealed class S370Card3505And3525Tests
    {
        private const byte CeDe = UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd;
        private UnitRecordTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new UnitRecordTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Reader3505_three_card_deck_then_unit_exception()
        {
            _rig.Reader3505.LoadDeck(S370CardDeck.FromText("CARD ONE\nCARD TWO\nCARD THREE\n", S370CodePage.Default));
            _rig.Reader3505.PressEndOfFile();
            StartReader();

            string[] expected = { "CARD ONE", "CARD TWO", "CARD THREE" };
            for (int i = 0; i < 3; i++)
            {
                Assert.That(UnitRecordTestRig.UnitStatus(ReadFeed()), Is.EqualTo(CeDe), "card " + (i + 1));
                Assert.That(Text(0x1000, 80), Is.EqualTo(expected[i].PadRight(80)));
            }

            // Page 90: unit exception at initial selection for the first read after the last card.
            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitException));
            Assert.That(_rig.Reader3505.EndOfFile, Is.False);
            Assert.That(_rig.Reader3505.Ready, Is.False);
        }

        [Test]
        public void Reader3505_device_end_comes_one_75_ms_card_cycle_after_channel_end()
        {
            _rig.Reader3505.LoadDeck(S370CardDeck.FromText("A\nB\nC\n", S370CodePage.Default));
            _rig.Reader3505.PressEndOfFile();
            StartReader();
            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long ceAt = _rig.Now;
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Reader3505Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Now - ceAt, Is.InRange(74_980_000L, 75_020_000L), "3505 B1: 800 cards per minute, 75 ms a cycle");
        }

        [Test]
        public void Reader3505_not_ready_gives_intervention_required_in_four_sense_bytes()
        {
            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            byte[] sense = _rig.Sense(UnitRecordTestRig.Reader3505Address, 4);
            Assert.That(sense, Is.EqualTo(new byte[] { S370CardReader3505.Sense0InterventionRequired, S370CardReader3505.Sense1RetryAfterIntervention, 0, 0 }));
        }

        [Test]
        public void Reader3505_formatted_read_on_an_unformatted_reader_is_command_reject()
        {
            _rig.Reader3505.LoadDeck(S370CardDeck.FromText("A\nB\nC\n", S370CodePage.Default));
            StartReader();
            _rig.Ccw(0x100, 0x22, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            byte[] sense = _rig.Sense(UnitRecordTestRig.Reader3505Address, 4);
            Assert.That(sense[0], Is.EqualTo(S370CardReader3505.Sense0CommandReject));
            Assert.That(sense[1], Is.EqualTo(S370CardReader3505.Sense1PermanentError));
        }

        [Test]
        public void Punch3525_cards_reach_the_host_file_and_device_end_is_one_card_cycle()
        {
            string path = Path.Combine(_rig.Folder, "punch3525.txt");
            _rig.Punch3525.AttachOutput(path, S370PunchOutputFormat.Text);
            _rig.Punch3525.LoadBlankCards(10);
            _rig.Punch3525.PressStart();
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Punch3525Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));

            Ebcdic(0x1000, "OUTPUT CARD");
            _rig.Ccw(0x100, S370CardPunch3525.CommandWrite, 0x1000, UnitRecordTestRig.SLI, 11);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Punch3525Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long ceAt = _rig.Now;
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Punch3525Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Now - ceAt, Is.InRange(199_980_000L, 200_020_000L), "3525 P3: 300 cards per minute, 200 ms a cycle");

            _rig.Punch3525.DetachOutput();
            Assert.That(File.ReadAllText(path), Is.EqualTo("OUTPUT CARD\n"));
        }

        [Test]
        public void Punch3525_feed_is_command_reject_without_the_read_or_print_feature()
        {
            _rig.Punch3525.LoadBlankCards(10);
            _rig.Punch3525.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.Punch3525Address);
            _rig.Ccw(0x100, 0x23, 0, 0, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Punch3525Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.Punch3525Address, 4)[0], Is.EqualTo(S370CardPunch3525.Sense0CommandReject));
        }

        [Test]
        public void Punch3525_not_ready_is_intervention_required()
        {
            Ebcdic(0x1000, "X");
            _rig.Ccw(0x100, S370CardPunch3525.CommandWrite, 0x1000, UnitRecordTestRig.SLI, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Punch3525Address, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.Punch3525Address, 4)[0], Is.EqualTo(S370CardPunch3525.Sense0InterventionRequired));
        }

        [Test]
        public void Reader3505_card_cycle_goes_on_through_a_system_reset_and_gives_its_device_end()
        {
            // GA21-9124-5 page 86: system reset as selective reset; "between Channel End and
            // Device End, it has no effect because the device is in mechanical motion".
            _rig.Reader3505.LoadDeck(S370CardDeck.FromText("A\nB\nC\n", S370CodePage.Default));
            _rig.Reader3505.PressEndOfFile();
            StartReader();
            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.Reader3505Address, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            Assert.That(_rig.Reader3505.Busy, Is.True);

            _rig.Channels.IoSystemReset();

            Assert.That(_rig.Reader3505.Busy, Is.True, "the card cycle goes on");
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Reader3505Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
        }

        [Test]
        public void Reader2540_system_reset_during_a_card_cycle_lets_the_card_finish()
        {
            // GA24-3312-9 page 9 (2821): "If devices are in mechanical motion when system reset
            // is given, the results are unpredictable."
            _rig.Reader.LoadDeck(S370CardDeck.FromText("A\nB\nC\nD\n", S370CodePage.Default));
            _rig.Reader.PressEndOfFile();
            _rig.Reader.PressStart();
            _rig.WaitInterruption(UnitRecordTestRig.ReaderAddress);
            _rig.Ccw(0x100, S370CardReader2540.CommandReadFeedR1, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.ReaderAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            Assert.That(_rig.Reader.Busy, Is.True);

            // Chosen: the malfunction reset rule of pages 10-11, the motion goes on to its device end.
            Assert.DoesNotThrow(() => _rig.Channels.IoSystemReset());
            Assert.That(_rig.Reader.Busy, Is.True);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.ReaderAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Reader.CardsStacked(0), Is.EqualTo(1));
        }

        [Test]
        public void An_idle_printer_takes_a_system_reset_without_complaint()
        {
            Assert.DoesNotThrow(() => _rig.Channels.IoSystemReset());
            Assert.That(_rig.Printer.PendingStatus, Is.EqualTo(S370UnitStatus.None));
            Assert.That(_rig.Printer3211.PendingStatus, Is.EqualTo(S370UnitStatus.None));
        }

        private void StartReader()
        {
            _rig.Reader3505.PressStart();
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.Reader3505Address)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
        }

        private ulong ReadFeed()
        {
            _rig.Ccw(0x100, S370CardReader3505.CommandReadFeed, 0x1000, UnitRecordTestRig.CC, 80);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            return _rig.Run(UnitRecordTestRig.Reader3505Address, 0x100);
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
