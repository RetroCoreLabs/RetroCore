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
    /// <summary>Clock, modem signals, line file, and the bit level of SDLC (GA27-3093-3 pages 31 and 32).</summary>
    [TestFixture]
    public sealed class LineTests
    {
        [Test]
        public void A_clock_whose_bit_is_no_whole_number_of_nanoseconds_does_not_drift()
        {
            LineClock clock = new LineClock(9600);
            long time = 0;
            for (int i = 0; i < 9600 * 3; i++) time = clock.NextAfter(time);
            Assert.That(time, Is.EqualTo(3_000_000_000L));
            Assert.That(clock.NextAfter(0), Is.EqualTo(104_166));
            Assert.That(clock.NextAfter(104_166), Is.EqualTo(208_333));
        }

        [Test]
        public void Clear_to_send_follows_request_to_send_after_the_turnaround()
        {
            CommLine line = new CommLine(new CommLineSettings { TurnaroundNanoseconds = 5_000 }, null);
            line.SetControls(true, true, 1_000);
            Assert.That(line.ClearToSend(5_999), Is.False);
            Assert.That(line.NextChange(1_000), Is.EqualTo(6_000));
            Assert.That(line.ClearToSend(6_000), Is.True);
            line.SetControls(true, false, 7_000);
            Assert.That(line.ClearToSend(7_000), Is.False);
        }

        [Test]
        public void A_switched_line_rings_until_data_terminal_ready_and_a_leased_one_has_data_set_ready()
        {
            CommLineSettings settings = new CommLineSettings { Switched = true, Station = CommLineStationKind.Ibm3274 };
            CommLine line = new CommLine(settings, settings.CreateStation());
            Assert.That(line.RingIndicator && !line.DataSetReady, Is.True);
            line.SetControls(true, false, 0);
            Assert.That(!line.RingIndicator && line.DataSetReady, Is.True);
            Assert.That(new CommLine(new CommLineSettings(), null).DataSetReady, Is.True);
            Assert.That(new CommLine(new CommLineSettings { Switched = true }, null).RingIndicator, Is.False);
        }

        [Test]
        public void A_leased_line_never_rings()
        {
            // Ring indicator is a switched line's call (GA27-3051-5 appendix C): with the far end
            // there and data terminal ready off, a leased line still does not ring.
            CommLineSettings settings = new CommLineSettings { Station = CommLineStationKind.Ibm3274 };
            CommLine line = new CommLine(settings, settings.CreateStation());
            Assert.That(line.Station!.Connected && !line.DataTerminalReady, Is.True);
            Assert.That(line.RingIndicator, Is.False);
            line.SetControls(true, false, 0);
            Assert.That(line.RingIndicator, Is.False);
        }

        [Test]
        public void A_frame_one_bit_short_of_its_last_byte_is_dropped_even_where_the_flag_would_fill_it()
        {
            // The bit before the closing flag is taken away. Where it was a zero, the flag's own
            // first zero takes its place and the check still comes out right: only the 8-bit
            // boundary rule (GA27-3093-3 page 32) can see that the frame is short.
            SdlcBitSender sender = new SdlcBitSender(64, false);
            int filledByTheFlag = 0;
            for (int value = 0; value < 256; value++)
            {
                sender.Begin();
                sender.Add(0xC1, 0x10, new[] { (byte)value });
                string bits = Send(sender);
                int flagAt = bits.Length - 8;
                if (bits[flagAt - 1] == '0') filledByTheFlag++;
                string shortened = bits.Substring(0, flagAt - 1) + bits.Substring(flagAt);
                SdlcBitReceiver receiver = new SdlcBitReceiver(64, false);
                Assert.That(Receive(receiver, shortened).Count, Is.Zero, "information byte " + value);
                Assert.That(receiver.Dropped, Is.EqualTo(1), "information byte " + value);
            }

            Assert.That(filledByTheFlag, Is.GreaterThan(0), "some frames end in a zero, so the test reaches the rule");
        }

        [Test]
        public void The_bits_on_the_line_are_zeros_flag_address_low_bit_first_with_inserted_zeros_and_a_flag()
        {
            SdlcBitSender sender = new SdlcBitSender(64, false);
            sender.Begin();
            sender.Add(0xC1, 0x7F, new byte[] { 0xFF });
            string bits = Send(sender);
            Assert.That(bits, Does.StartWith("0000000000000000" + "01111110" + "10000011" + "1110" + "11110" + "111110" + "111"));
            Assert.That(bits, Does.EndWith("01111110"));
        }

        [Test]
        public void The_frame_check_is_the_published_value()
        {
            // The CRC-16/X-25 check value: "123456789" gives 906E, sent low byte first.
            SdlcBitSender sender = new SdlcBitSender(64, false);
            sender.Begin();
            sender.Add((byte)'1', (byte)'2', "3456789"u8);
            string bits = Send(sender);
            string check = "01110110" + "00001001";
            Assert.That(bits, Does.EndWith(check + "01111110"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Every_byte_value_and_a_check_that_ends_in_ones_come_back(bool nrzi)
        {
            SdlcBitSender sender = new SdlcBitSender(1024, nrzi);
            SdlcBitReceiver receiver = new SdlcBitReceiver(1024, nrzi);
            byte[] information = new byte[256];
            for (int i = 0; i < 256; i++) information[i] = (byte)i;
            for (int last = 0; last < 256; last++)
            {
                information[255] = (byte)last;
                sender.Begin();
                sender.Add(0xC1, 0x10, information);
                List<byte[]> frames = Receive(receiver, Send(sender));
                Assert.That(frames.Count, Is.EqualTo(1), "last byte " + last);
                Assert.That(frames[0].AsSpan(2).SequenceEqual(information), Is.True);
                receiver.Reset();
            }
        }

        [Test]
        public void Two_frames_share_the_flag_between_them()
        {
            SdlcBitSender sender = new SdlcBitSender(64, false);
            sender.Begin();
            sender.Add(0xC1, 0x00, new byte[] { 1 });
            sender.Add(0xC1, 0x12, new byte[] { 2 });
            List<byte[]> frames = Receive(new SdlcBitReceiver(64, false), Send(sender));
            Assert.That(frames.Count, Is.EqualTo(2));
            Assert.That(frames[1], Is.EqualTo(new byte[] { 0xC1, 0x12, 2 }));
        }

        [Test]
        public void One_wrong_bit_anywhere_in_a_frame_loses_it()
        {
            SdlcBitSender sender = new SdlcBitSender(64, false);
            sender.Begin();
            sender.Add(0xC1, 0x93, default);
            string bits = Send(sender);
            for (int i = 24; i < bits.Length - 8; i++)
            {
                string wrong = bits.Substring(0, i) + (bits[i] == '0' ? '1' : '0') + bits.Substring(i + 1);
                Assert.That(Receive(new SdlcBitReceiver(64, false), wrong).Count, Is.Zero, "bit " + i);
            }
        }

        [Test]
        public void An_abort_ends_a_frame()
        {
            SdlcBitSender sender = new SdlcBitSender(64, false);
            sender.Begin();
            sender.Add(0xC1, 0x93, default);
            string bits = Send(sender);
            string aborted = bits.Substring(0, bits.Length - 8) + "1111111" + "0" + bits.Substring(16);
            SdlcBitReceiver receiver = new SdlcBitReceiver(64, false);
            Assert.That(Receive(receiver, aborted).Count, Is.EqualTo(1));
            Assert.That(receiver.Dropped, Is.Zero);
        }

        [Test]
        public void A_short_frame_and_one_off_its_byte_boundary_are_dropped()
        {
            SdlcBitReceiver receiver = new SdlcBitReceiver(64, false);
            Assert.That(Receive(receiver, "01111110" + "000000000000" + "01111110" + "0000000000000000" + "01111110").Count, Is.Zero);
            Assert.That(receiver.Dropped, Is.EqualTo(2));
        }

        [Test]
        public void The_file_gives_clocks_and_lines()
        {
            CommLineFile file = CommLineFile.Parse("# lines\r\n\r\nclocks 1200,600\r\n"
                + "line 021 speed=2400 modem=switched turnaround=3 station=3274 address=C2 id=12345 nrzi=on\r\n"
                + "line 020 station=tcp port=5000 listen=127.0.0.2\r\n");
            Assert.That(file.Clocks.ToArray(), Is.EqualTo(new[] { 600, 1200 }));
            Assert.That(file.Lines.Count, Is.EqualTo(2));
            CommLineSettings a = file.Lines[0x21];
            Assert.That((a.BitsPerSecond, a.Switched, a.TurnaroundNanoseconds, a.Station, a.StationAddress, a.TerminalId, a.Nrzi),
                Is.EqualTo((2400, true, 3_000_000L, CommLineStationKind.Ibm3274, (byte)0xC2, 0x12345u, true)));
            CommLineSettings b = file.Lines[0x20];
            Assert.That((b.Station, b.Port, b.ListenAddress), Is.EqualTo((CommLineStationKind.Tcp, 5000, "127.0.0.2")));
        }

        [Test]
        public void A_line_can_call_its_far_end()
        {
            CommLineFile file = CommLineFile.Parse("line 020 station=tcp call=other-machine:33705");
            CommLineSettings line = file.Lines[0x20];
            Assert.That((line.CallHost, line.CallPort, line.Port), Is.EqualTo(("other-machine", 33705, 0)));
            Assert.That(CommLineFile.Help, Does.Contain("call=HOST:PORT"));
        }

        [TestCase("line 01F", "020 to 07F")]
        [TestCase("line 080", "020 to 07F")]
        [TestCase("line 020 speed=0", "speed")]
        [TestCase("line 020 modem=x", "modem")]
        [TestCase("line 020 station=x", "station")]
        [TestCase("line 020 address=FF", "FF")]
        [TestCase("line 020 id=1", "id")]
        [TestCase("line 020 what=1", "what")]
        [TestCase("line 020 speed", "NAME=VALUE")]
        [TestCase("line 020\nline 020", "line 2: the interface address is there twice")]
        [TestCase("clocks 1,2", "clock")]
        [TestCase("clocks 100,200,300,400,500", "four")]
        [TestCase("lines", "lines")]
        [TestCase("line 020 station=tcp call=host", "HOST:PORT")]
        [TestCase("line 020 station=tcp call=host:0", "port of call")]
        [TestCase("line 020 station=3274 call=host:1", "call is for")]
        [TestCase("line 020 station=tcp port=5 call=host:1", "not both")]
        public void A_wrong_file_says_what_is_wrong(string text, string expected)
        {
            FormatException? error = Assert.Throws<FormatException>(() => CommLineFile.Parse(text));
            Assert.That(error!.Message, Does.Contain(expected));
        }

        internal static string Send(SdlcBitSender sender)
        {
            char[] bits = new char[8192];
            int count = 0;
            while (!sender.Done) bits[count++] = sender.Next() ? '1' : '0';
            return new string(bits, 0, count);
        }

        internal static List<byte[]> Receive(SdlcBitReceiver receiver, string bits)
        {
            List<byte[]> frames = new List<byte[]>();
            for (int i = 0; i < bits.Length; i++)
            {
                if (receiver.Receive(bits[i] == '1')) frames.Add(receiver.Frame.ToArray());
            }

            return frames;
        }
    }
}
