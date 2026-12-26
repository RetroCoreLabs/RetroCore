//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>The 3274's link half, from the primary's end of the line (GA23-0061-2 pages 5-56 to 5-60).</summary>
    [TestFixture]
    public sealed class Ibm3274SdlcStationTests
    {
        private const byte Address = 0xC1;
        private readonly CommLineSettings _settings = new CommLineSettings { Station = CommLineStationKind.Ibm3274, TerminalId = 0x12345, TurnaroundNanoseconds = 10_000_000 };
        private Ibm3274SdlcStation _station = null!;
        private CommLine _line = null!;
        private long _time;
        private int _marksBeforeReply;

        [SetUp]
        public void SetUp()
        {
            _station = new Ibm3274SdlcStation(_settings);
            _line = new CommLine(_settings, _station);
            _time = 0;
            _line.SetControls(true, false, 0);
        }

        [Test]
        public void Snrm_is_answered_UA_and_disc_UA_then_DM()
        {
            Assert.That(One(0x93), Is.EqualTo(new byte[] { Address, 0x73 }));
            Assert.That(_station.NormalResponseMode, Is.True);
            Assert.That(One(0x53), Is.EqualTo(new byte[] { Address, 0x73 }));
            Assert.That(One(0x53), Is.EqualTo(new byte[] { Address, 0x1F }));
        }

        [TestCase(0x11)]
        [TestCase(0x10)]
        [TestCase(0x19)]
        [TestCase(0x97)]
        public void In_disconnected_mode_every_other_polled_command_gets_DM(byte control)
        {
            Assert.That(One(control), Is.EqualTo(new byte[] { Address, 0x1F }));
            Assert.That(_station.LastProblem, Is.Empty);
        }

        [Test]
        public void Nothing_is_sent_without_a_poll_for_another_address_or_for_a_bad_frame()
        {
            Assert.That(Exchange(Frame(Address, 0x83)), Is.Empty);
            Assert.That(_station.NormalResponseMode, Is.True, "SNRM without the poll bit is taken");
            Assert.That(Exchange(Frame(0xC2, 0x93)), Is.Empty);
            string bad = Frame(Address, 0x93);
            Assert.That(Exchange(bad.Substring(0, 30) + (bad[30] == '0' ? '1' : '0') + bad.Substring(31)), Is.Empty);
            Assert.That(_station.DroppedFrames, Is.EqualTo(1));
        }

        [Test]
        public void The_reply_comes_a_turnaround_after_the_other_carrier_went_with_marks_until_then()
        {
            Exchange(Frame(Address, 0x93));

            // 10 ms at 9600 bits a second are 96 bit times.
            Assert.That(_marksBeforeReply, Is.InRange(95, 97));
        }

        [Test]
        public void Xid_gives_the_terminal_identification_and_test_comes_back()
        {
            Assert.That(One(0xBF), Is.EqualTo(new byte[] { Address, 0xBF, 0x02, 0x00, 0x01, 0x71, 0x23, 0x45 }));
            Assert.That(One(0xF3, 1, 2, 3), Is.EqualTo(new byte[] { Address, 0xF3, 1, 2, 3 }));
        }

        [Test]
        public void Information_is_numbered_confirmed_and_sent_again_until_it_is()
        {
            One(0x93);
            List<byte[]> messages = new List<byte[]>();
            _station.MessageReceived += message => messages.Add(message.ToArray());
            Assert.That(_station.Send(new byte[] { 0xA1 }) && _station.Send(new byte[] { 0xA2 }), Is.True);

            // I frame 0, polled: the two queued frames, the second with the final bit, both confirm it.
            List<byte[]> reply = Exchange(Frame(Address, 0x10, 9, 8));
            Assert.That(messages.Count, Is.EqualTo(1));
            Assert.That(messages[0], Is.EqualTo(new byte[] { 9, 8 }));
            Assert.That(reply, Is.EqualTo(new[] { new byte[] { Address, 0x20, 0xA1 }, new byte[] { Address, 0x32, 0xA2 } }));

            // RR that confirms only the first: the second again.
            Assert.That(One(0x31), Is.EqualTo(new byte[] { Address, 0x32, 0xA2 }));
            Assert.That(One(0x51), Is.EqualTo(new byte[] { Address, 0x31 }));
        }

        [Test]
        public void A_frame_out_of_sequence_is_not_taken()
        {
            One(0x93);
            int count = 0;
            _station.MessageReceived += _ => count++;
            Assert.That(One(0x12, 1), Is.EqualTo(new byte[] { Address, 0x11 }));
            Assert.That(count, Is.Zero);
            Assert.That(One(0x10, 1), Is.EqualTo(new byte[] { Address, 0x31 }));
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void Receive_not_ready_holds_the_information_both_ways()
        {
            One(0x93);
            int count = 0;
            _station.MessageReceived += _ => count++;
            _station.Send(new byte[] { 0xA1 });
            Assert.That(One(0x15), Is.EqualTo(new byte[] { Address, 0x11 }), "RNR from the primary");
            Assert.That(One(0x11), Is.EqualTo(new byte[] { Address, 0x10, 0xA1 }), "RR clears it");
            _station.Busy = true;
            Assert.That(One(0x30, 5), Is.EqualTo(new byte[] { Address, 0x15 }));
            Assert.That(count, Is.Zero);
        }

        [Test]
        public void After_a_poll_was_answered_a_frame_without_the_poll_bit_gets_no_answer()
        {
            // Pages 5-56 and 5-57: after a transmission, a new one waits for a subsequent frame with
            // the P bit set to 1; the poll of one exchange does not carry over to the next.
            Assert.That(One(0x93), Is.EqualTo(new byte[] { Address, 0x73 }));
            Assert.That(Exchange(Frame(Address, 0x01)), Is.Empty, "RR without the poll bit");
            Assert.That(Exchange(Frame(Address, 0xAF)), Is.Empty, "XID without the poll bit");
            Assert.That(One(0x11), Is.EqualTo(new byte[] { Address, 0x11 }));
        }

        [Test]
        public void Receive_not_ready_holds_over_polls_and_an_information_frame_with_the_poll_bit_clears_it()
        {
            One(0x93);
            _station.MessageReceived += _ => { };
            _station.Send(new byte[] { 0xA1 });
            Assert.That(One(0x15), Is.EqualTo(new byte[] { Address, 0x11 }));
            Assert.That(One(0x15), Is.EqualTo(new byte[] { Address, 0x11 }), "still busy");

            // Page 5-57: "until an RR or I frame with the poll bit on is received".
            Assert.That(One(0x10, 7), Is.EqualTo(new byte[] { Address, 0x30, 0xA1 }));
        }

        [Test]
        public void In_the_frame_reject_condition_information_is_not_taken()
        {
            One(0x93);
            int count = 0;
            _station.MessageReceived += _ => count++;
            Assert.That(One(0x19)[1], Is.EqualTo(0x97));
            Assert.That(One(0x10, 1, 2)[1], Is.EqualTo(0x97), "the reject is sent again");
            Assert.That(count, Is.Zero, "the information frame was not taken");
        }

        // Status bits w X'01', x X'02', y X'04', z X'08': GA27-3093-3 page 41, Figure 19, drawn with the
        // first-sent (low-order) bit on the left, as byte 1 of the same field shows; ISO 4335 agrees.
        [TestCase(0x19, 0x01, TestName = "Frame_reject_for_REJ")]
        [TestCase(0x97, 0x01, TestName = "Frame_reject_for_SIM")]
        [TestCase(0x71, 0x08, TestName = "Frame_reject_for_a_count_never_sent")]
        public void Frame_reject_stays_until_snrm(byte control, byte status)
        {
            One(0x93);
            byte rejected = (control & 3) == 3 ? (byte)(control & 0xEF) : control;
            Assert.That(One(control), Is.EqualTo(new byte[] { Address, 0x97, rejected, 0, status }));
            Assert.That(One(0x11)[1], Is.EqualTo(0x97));
            Assert.That(One(0xBF)[1], Is.EqualTo(0x97), "before XID");
            Assert.That(One(0x93)[1], Is.EqualTo(0x73));
            Assert.That(One(0x11)[1], Is.EqualTo(0x11));
        }

        [Test]
        public void Frame_reject_for_a_supervisory_frame_with_information_sets_bit_x()
        {
            One(0x93);
            Assert.That(One(0x11, 5), Is.EqualTo(new byte[] { Address, 0x97, 0x11, 0, 0x02 }));
        }

        [Test]
        public void A_message_with_nothing_to_take_it_stops_the_station_and_says_so()
        {
            One(0x93);
            string problem = string.Empty;
            _station.Problem += text => problem = text;
            Assert.That(Exchange(Frame(Address, 0x10, 1)), Is.Empty);
            Assert.That(problem, Does.Contain("SNA half of the 3274 is not built"));
            Assert.That(_station.Connected, Is.False);
        }

        private static string Frame(byte address, byte control, params byte[] information)
        {
            SdlcBitSender sender = new SdlcBitSender(512, false);
            sender.Begin();
            sender.Add(address, control, information);
            return LineTests.Send(sender);
        }

        private byte[] One(byte control, params byte[] information)
        {
            List<byte[]> reply = Exchange(Frame(Address, control, information));
            Assert.That(reply.Count, Is.EqualTo(1));
            return reply[0];
        }

        private List<byte[]> Exchange(string bits)
        {
            _line.SetControls(true, true, _time);
            while (!_line.ClearToSend(_time)) Bit(false, true);
            for (int i = 0; i < bits.Length; i++) Bit(true, bits[i] == '1');
            _line.SetControls(true, false, _time);
            SdlcBitReceiver receiver = new SdlcBitReceiver(1024, false);
            List<byte[]> frames = new List<byte[]>();
            bool data = false;
            _marksBeforeReply = 0;
            long end = _time + 100_000_000;
            while (_time < end || _line.CarrierDetect)
            {
                bool before = _line.CarrierDetect;
                bool mark = Bit(false, true);
                if (!before && !_line.CarrierDetect) continue;
                if (mark && !data) _marksBeforeReply++;
                else data = true;
                if (receiver.Receive(mark)) frames.Add(receiver.Frame.ToArray());
            }

            return frames;
        }

        private bool Bit(bool sending, bool mark)
        {
            _time = _line.NextBit(_time);
            return _line.Bit(sending, mark, _time);
        }
    }
}
