//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Devices.S370.Display3270;

namespace RetroCore.Devices.S370.CommLines.Tests
{
    /// <summary>
    /// The SNA half of the 3274, from the host's end of an SDLC line: every message goes over the
    /// line bit by bit as information frames, and every answer is read back off the line
    /// (GA23-0061-2 chapter 5; GA27-3136-5 for the formats).
    /// </summary>
    [TestFixture]
    public sealed class Ibm3274SnaTests
    {
        private const byte Address = 0xC1;
        private const byte Sscp = 0x00;
        private const byte Plu = 0x01;
        private const byte Lu = 0x02;

        // The Bind Default for LU type 2 (GA23-0061-2 chapter 5), model 2: bytes 0 to 26.
        private static readonly byte[] DefaultBind =
        {
            0x31, 0x01, 0x03, 0x03, 0xB1, 0x90, 0x30, 0x80, 0x00, 0x00, 0x87, 0x87, 0x00, 0x00, 0x02,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00,
        };

        private readonly CommLineSettings _settings = new CommLineSettings
        {
            Station = CommLineStationKind.Ibm3274,
            TurnaroundNanoseconds = 1_000_000,
            BitsPerSecond = 56_000,
            Units = 2,
            DisplayModel = 2,
        };

        private Ibm3274SdlcStation _station = null!;
        private CommLine _line = null!;
        private Ibm3274Sna _sna = null!;
        private Client _client = null!;
        private List<string> _problems = null!;
        private long _time;
        private int _sendNumber;
        private int _receiveNumber;
        private ushort _snf;

        [SetUp]
        public void SetUp()
        {
            _station = (Ibm3274SdlcStation)_settings.CreateStation()!;
            _sna = _station.Sna!;
            _line = new CommLine(_settings, _station);
            _problems = new List<string>();
            _station.Problem += m => _problems.Add(m);
            _client = new Client();
            _time = 0;
            _sendNumber = 0;
            _receiveNumber = 0;
            _snf = 0;
            _line.SetControls(true, false, 0);
            Assert.That(Unnumbered(0x93), Is.EqualTo(0x73), "SNRM, UA");
        }

        [Test]
        public void Actpu_is_answered_with_its_type_and_a_unit_before_it_gets_pu_not_active()
        {
            Assert.That(Sense(Request(Lu, Sscp, Sc(), 0x0D, 0x01)), Is.EqualTo(0x80080000u), "ACTLU before ACTPU");
            byte[] reply = Request(0x00, Sscp, Sc(), 0x11, 0x01, 0x22, 0, 0, 0, 0, 0, 1);
            Assert.That(Ru(reply)[0], Is.EqualTo(0x11));
            Assert.That(Ru(reply)[1], Is.EqualTo(0x01), "format 0, cold");
            Assert.That(reply[6] & 0xFC, Is.EqualTo(0xE8), "positive response, SC, FI, only element");
            Assert.That(reply[2], Is.EqualTo(Sscp), "DAF' is the request's OAF'");
            Assert.That(_sna.PhysicalUnitActive, Is.True);
        }

        [Test]
        public void A_unit_request_before_actlu_gets_lu_not_active_and_after_dactlu_too()
        {
            Actpu();
            Assert.That(Sense(Request(Lu, Plu, Sc(), DefaultBind)), Is.EqualTo(0x80090000u));
            Actlu(Lu);
            Assert.That(Ru(Request(Lu, Sscp, Sc(), 0x0E))[0], Is.EqualTo(0x0E), "DACTLU");
            Assert.That(Sense(Request(Lu, Plu, Sc(), DefaultBind)), Is.EqualTo(0x80090000u));
        }

        [Test]
        public void Actlu_gives_the_power_of_the_display_in_control_vector_0C()
        {
            Actpu();
            byte[] off = Ru(Request(Lu, Sscp, Sc(), 0x0D, 0x01, 0x01));
            Assert.That(off.Length, Is.EqualTo(24));
            Assert.That(off[8], Is.EqualTo(0x0C));
            Assert.That(off[10], Is.EqualTo(0x01), "cannot currently act as secondary: power off");

            PowerOn(Lu);
            byte[] on = Ru(Request(Lu, Sscp, Sc(), 0x0D, 0x01, 0x01));
            Assert.That(on[10], Is.EqualTo(0x03), "can now act as secondary: power on");
        }

        [Test]
        public void Power_on_while_the_sscp_owns_the_unit_sends_notify()
        {
            Actpu();
            Actlu(Lu);
            _sna.Units[0].StationConnected(_client);
            List<byte[]> sent = Poll();
            byte[]? notify = null;
            for (int i = 0; i < sent.Count; i++) if ((sent[i][6] & 0x80) == 0) notify = sent[i];
            Assert.That(notify, Is.Not.Null);
            Assert.That(notify![0], Is.EqualTo(0x2C));
            Assert.That(notify[2], Is.EqualTo(0x00));
            Assert.That(notify[3], Is.EqualTo(Lu));
            Assert.That(Ru(notify), Is.EqualTo(new byte[] { 0x81, 0x06, 0x20, 0x0C, 0x06, 0x03, 0, 0, 0, 0, 0 }));
        }

        [Test]
        public void A_bind_to_a_display_with_its_power_off_gets_0845()
        {
            Actpu();
            Actlu(Lu);
            Assert.That(Sense(Request(Lu, Plu, Sc(), DefaultBind)), Is.EqualTo(0x08450000u));
        }

        [TestCase(4, 0xB0, TestName = "Byte 4 bit 7 is 0")]
        [TestCase(4, 0xF1, TestName = "Byte 4 bit 1 is 1")]
        [TestCase(4, 0x81, TestName = "Byte 4 bits 2-3 are 00")]
        [TestCase(5, 0x10, TestName = "Byte 5 bit 0 is 0")]
        [TestCase(6, 0x10, TestName = "Byte 6 bit 2 is 0")]
        [TestCase(7, 0x40, TestName = "Byte 7 bits 0-1 are 01")]
        [TestCase(7, 0xA0, TestName = "Byte 7 bit 2 is 1")]
        [TestCase(10, 0x82, TestName = "Byte 10 asks for 32-byte RUs")]
        [TestCase(14, 0x03, TestName = "Byte 14 is LU type 3")]
        [TestCase(24, 0x01, TestName = "Byte 24 asks for a model 1 screen on a model 2")]
        [TestCase(26, 0x01, TestName = "Byte 26 is not 0")]
        public void A_bind_figure_5_22_rejects_gets_0821(int at, int value)
        {
            Actpu();
            Actlu(Lu);
            PowerOn(Lu);
            byte[] bind = (byte[])DefaultBind.Clone();
            bind[at] = (byte)value;
            Assert.That(Sense(Request(Lu, Plu, Sc(), bind)), Is.EqualTo(0x08210000u));
            Assert.That(_sna.Units[0].Bound, Is.False);
        }

        [Test]
        public void A_second_bind_gets_0815_from_the_same_sender_and_0805_from_another()
        {
            Bound();
            Assert.That(Sense(Request(Lu, Plu, Sc(), DefaultBind)), Is.EqualTo(0x08150000u));
            Assert.That(Sense(Request(Lu, 0x05, Sc(), DefaultBind)), Is.EqualTo(0x08050000u));
        }

        [Test]
        public void Data_before_start_data_traffic_gets_2005()
        {
            Bound();
            Assert.That(Sense(Data(0xF5, 0xC3, 0x11, 0x40, 0x40)), Is.EqualTo(0x20050000u));
        }

        [Test]
        public void An_erase_write_reaches_the_display_and_the_screen()
        {
            Active();
            byte[] reply = Data(0xF5, 0xC3, 0x11, 0x40, 0x40, 0xC8, 0xC9);
            Assert.That(reply[6], Is.EqualTo(0x83), "positive FMD response, only element");
            Assert.That(Ru(reply), Is.Empty);
            byte[] last = _client.Records[_client.Records.Count - 1];
            Assert.That(last, Is.EqualTo(new byte[] { 0xF5, 0xC3, 0x11, 0x40, 0x40, 0xC8, 0xC9 }));
            Assert.That(_sna.Units[0].Screen.GetByte(0), Is.EqualTo(0xC8));
            Assert.That(_sna.Units[0].Direction, Is.EqualTo(Ibm3274Direction.Send), "change direction at the end of the chain");
        }

        [Test]
        public void A_screen_sent_in_segments_is_put_together()
        {
            Active();
            byte[] stream = new byte[2 + 600];
            stream[0] = 0xF5;
            stream[1] = 0xC3;
            for (int i = 2; i < stream.Length; i++) stream[i] = 0xC1;
            _snf++;
            byte[] first = Piu(0x28, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0xA0 }, stream.AsSpan(0, 250));
            byte[] middle = Piu(0x20, Lu, Plu, _snf, default, stream.AsSpan(250, 256));
            byte[] last = Piu(0x24, Lu, Plu, _snf, default, stream.AsSpan(506));
            Assert.That(Information(first), Is.Empty);
            Assert.That(Information(middle), Is.Empty);
            List<byte[]> reply = Information(last);
            Assert.That(reply.Count, Is.EqualTo(1));
            Assert.That(reply[0][6], Is.EqualTo(0x83));
            Assert.That(_client.Records[_client.Records.Count - 1], Is.EqualTo(stream));
        }

        [Test]
        public void A_sequence_number_out_of_order_gets_2001()
        {
            Active();
            _snf++;
            Assert.That(Sense(Data(0xF1, 0xC3)), Is.EqualTo(0x20010000u));
        }

        [Test]
        public void With_exception_response_only_an_error_is_answered()
        {
            Active();
            _snf++;
            Assert.That(Information(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x90, 0xA0 }, new byte[] { 0xF1, 0xC3 })), Is.Empty, "no positive response");
            _snf += 2;
            byte[] reply = One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x90, 0x00 }, new byte[] { 0xF1, 0xC3 }));
            Assert.That(Sense(reply), Is.EqualTo(0x20010000u));
        }

        [Test]
        public void A_middle_element_without_a_first_gets_2002()
        {
            Active();
            _snf++;
            byte[] reply = One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x01, 0x80, 0x00 }, new byte[] { 0x40 }));
            Assert.That(Sense(reply), Is.EqualTo(0x20020000u));
        }

        [Test]
        public void A_query_without_change_direction_is_answered_out_of_turn()
        {
            // Ronny's decision of 2026-12-04, a deliberate departure from GA23-0061-2 pages 1-35
            // and 1-65 (which give X'0829'): TSO in TK5 sends its query in a chain with no change
            // direction, inside its own bracket, after its first screen. The 3274 passes it to the
            // display and sends the query reply at once, in the host's bracket, with change direction.
            Active();
            _snf++;
            One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0x80 }, new byte[] { 0xF5, 0xC3 }));
            int before = _client.Records.Count;
            _snf++;
            byte[] reply = One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0x00 }, new byte[] { 0xF3, 0x00, 0x05, 0x01, 0xFF, 0x02 }));
            Assert.That(reply[6] == 0x83 ? 0u : Sense(reply), Is.EqualTo(0u), "positive response, not X'0829'");
            Assert.That(_client.Records.Count, Is.EqualTo(before + 1), "the query reaches the display");
            Assert.That(_sna.Units[0].Direction, Is.EqualTo(Ibm3274Direction.Receive), "the host still holds the direction");

            // The display's query reply goes out although the host holds the direction.
            _sna.Units[0].StationRecord(new byte[] { 0x88, 0x00, 0x05, 0x81, 0x80, 0x80 });
            List<byte[]> sent = Poll();
            Assert.That(sent.Count, Is.EqualTo(1), "the query reply is sent out of turn");
            Assert.That(sent[0][8], Is.EqualTo(0x20), "inside the host's bracket (no begin bracket), change direction");
            Assert.That(Ru(sent[0]), Is.EqualTo(new byte[] { 0x88, 0x00, 0x05, 0x81, 0x80, 0x80 }));

            // Only the reply: an operator record after it waits for the direction as before.
            _sna.Units[0].StationRecord(new byte[] { 0x7D, 0x40, 0x40 });
            Assert.That(Poll(), Is.Empty, "the host has the direction");
        }

        [Test]
        public void A_first_element_between_brackets_without_begin_bracket_gets_2003()
        {
            Active();
            _snf++;
            byte[] reply = One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0x20 }, new byte[] { 0xF1, 0xC3 }));
            Assert.That(Sense(reply), Is.EqualTo(0x20030000u));
        }

        [Test]
        public void An_address_past_the_screen_gets_1005_and_does_not_reach_the_display()
        {
            Active();
            int before = _client.Records.Count;

            // SBA to row 26 of a 24-row screen: 14-bit address 2000.
            byte[] reply = Data(0xF1, 0xC3, 0x11, 0x07, 0xD0, 0xC1);
            Assert.That(Sense(reply), Is.EqualTo(0x10050000u));
            Assert.That(_client.Records.Count, Is.EqualTo(before));
        }

        [Test]
        public void Bind_byte_5_bits_2_and_3_give_the_response_the_3274_asks_for()
        {
            // GA27-3136-5 BIND byte 5 (secondary FM usage), bits 2-3 (mask X'30', bit 0 the
            // leftmost): b'10' definite response only. TK5's BINDs carry X'90', b'01' exception
            // only. Byte X'A0' asks for definite response: the operator's chain carries DR1 alone.
            Actpu();
            Actlu(Lu);
            PowerOn(Lu);
            byte[] bind = (byte[])DefaultBind.Clone();
            bind[5] = 0xA0;
            Assert.That(Ru(Request(Lu, Plu, Sc(), bind)), Is.EqualTo(new byte[] { 0x31 }));
            _snf = 0;
            Assert.That(Ru(Request(Lu, Plu, Sc(), 0xA0)), Is.EqualTo(new byte[] { 0xA0 }));

            // The host's chain with end bracket: contention, and the 3274 sends the operator's record.
            _sna.Units[0].StationRecord(new byte[] { 0x7D, 0x40, 0x40 });
            _snf++;
            List<byte[]> sent = Information(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0xC0 }, new byte[] { 0xF1, 0xC3 }));
            Assert.That(sent.Count, Is.EqualTo(2));
            Assert.That(sent[1][7], Is.EqualTo(0x80), "definite response 1 only, from bind byte 5 X'A0'");
        }

        [Test]
        public void The_operator_record_begins_a_bracket_and_waits_while_the_host_has_the_direction()
        {
            Active();

            // The host begins a bracket and keeps the direction (no change direction).
            _snf++;
            One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0x80 }, new byte[] { 0xF1, 0xC3 }));
            Assert.That(_sna.Units[0].Direction, Is.EqualTo(Ibm3274Direction.Receive));
            _sna.Units[0].StationRecord(new byte[] { 0x7D, 0x40, 0x40, 0x11, 0x40, 0x40, 0xC1 });
            Assert.That(Poll(), Is.Empty, "the host has the direction");

            // The host ends the bracket: contention, and the 3274 begins a new one in the same
            // answer, after the response.
            _snf++;
            List<byte[]> sent = Information(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0x40 }, new byte[] { 0xF1, 0xC3 }));
            Assert.That(sent.Count, Is.EqualTo(2));
            Assert.That(sent[0][6], Is.EqualTo(0x83));
            byte[] piu = sent[1];
            Assert.That(piu[0], Is.EqualTo(0x2C));
            Assert.That(piu[2], Is.EqualTo(Plu));
            Assert.That(piu[3], Is.EqualTo(Lu));
            Assert.That(piu[4] << 8 | piu[5], Is.EqualTo(1), "first sequence number");
            Assert.That(piu[6], Is.EqualTo(0x03), "FMD, only element");
            Assert.That(piu[7], Is.EqualTo(0x90), "exception response, from bind byte 5");
            Assert.That(piu[8], Is.EqualTo(0xA0), "begin bracket, change direction");
            Assert.That(Ru(piu), Is.EqualTo(new byte[] { 0x7D, 0x40, 0x40, 0x11, 0x40, 0x40, 0xC1 }));
            Assert.That(_sna.Units[0].Direction, Is.EqualTo(Ibm3274Direction.Receive));
        }
        [Test]
        public void After_unbind_data_gets_no_session()
        {
            Active();
            Assert.That(Ru(Request(Lu, Plu, Sc(), 0x32, 0x01))[0], Is.EqualTo(0x32));
            Assert.That(Sense(Data(0xF1, 0xC3)), Is.EqualTo(0x80050000u));
        }

        [Test]
        public void Dactpu_ends_everything_and_snrm_does_too()
        {
            Active();
            Assert.That(Ru(Request(0x00, Sscp, Sc(), 0x12))[0], Is.EqualTo(0x12));
            Assert.That(_sna.Units[0].Bound, Is.False);
            Assert.That(Sense(Request(Lu, Sscp, Sc(), 0x0D, 0x01)), Is.EqualTo(0x80080000u));

            Actpu();
            Actlu(Lu);
            Assert.That(Unnumbered(0x93), Is.EqualTo(0x73));
            _sendNumber = 0;
            _receiveNumber = 0;
            Assert.That(_sna.PhysicalUnitActive, Is.False);
            Assert.That(_sna.Units[0].Active, Is.False);
        }

        [Test]
        public void An_address_the_3274_does_not_have_gets_800F()
        {
            Actpu();
            Assert.That(Sense(Request(0x09, Sscp, Sc(), 0x0D, 0x01)), Is.EqualTo(0x800F0000u));
        }

        [Test]
        public void An_sscp_message_is_shown_on_the_display()
        {
            Actpu();
            Actlu(Lu);
            PowerOn(Lu);
            _snf++;
            byte[] reply = One(Piu(0x2C, Lu, Sscp, _snf, new byte[] { 0x03, 0x80, 0x00 }, new byte[] { 0xC8, 0xC9 }));
            Assert.That(reply[6], Is.EqualTo(0x83));
            byte[] shown = _client.Records[_client.Records.Count - 1];
            Assert.That(shown[0], Is.EqualTo(0xF5), "erase/write");
            Assert.That(shown[1], Is.EqualTo(0x02), "keyboard restore");
            Assert.That(shown[5], Is.EqualTo(0xC8));
            Assert.That(shown[6], Is.EqualTo(0xC9));
        }

        [Test]
        public void A_paced_request_with_exception_response_gets_an_isolated_pacing_response()
        {
            Active();
            _snf++;
            byte[] reply = One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x91, 0xA0 }, new byte[] { 0xF1, 0xC3 }));
            Assert.That(reply[6], Is.EqualTo(0x83));
            Assert.That(reply[7], Is.EqualTo(0x01), "pacing response only");
            Assert.That(Ru(reply), Is.Empty);
        }

        [Test]
        public void A_request_the_3274_does_not_carry_out_gets_1003_and_says_so()
        {
            Active();
            Assert.That(Sense(Request(Lu, Plu, Sc(), 0xA2, 0x01)), Is.EqualTo(0x10030000u), "STSN");
            Assert.That(_problems.Count, Is.EqualTo(1));
            Assert.That(_problems[0], Does.Contain("not built"));
        }

        private static byte[] Sc() => new byte[] { 0x6B, 0x80, 0x00 };

        private static uint Sense(byte[] piu)
        {
            Assert.That(piu[6] & 0x84, Is.EqualTo(0x84), "a negative response with sense data");
            byte[] ru = Ru(piu);
            return (uint)(ru[0] << 24 | ru[1] << 16 | ru[2] << 8 | ru[3]);
        }

        private static byte[] Ru(byte[] piu) => piu.AsSpan(9).ToArray();

        private static byte[] Piu(byte th0, byte daf, byte oaf, ushort snf, ReadOnlySpan<byte> rh, ReadOnlySpan<byte> ru)
        {
            byte[] piu = new byte[6 + rh.Length + ru.Length];
            piu[0] = th0;
            piu[2] = daf;
            piu[3] = oaf;
            piu[4] = (byte)(snf >> 8);
            piu[5] = (byte)snf;
            rh.CopyTo(piu.AsSpan(6));
            ru.CopyTo(piu.AsSpan(6 + rh.Length));
            return piu;
        }

        private void Actpu() => Assert.That(Ru(Request(0x00, Sscp, Sc(), 0x11, 0x01))[0], Is.EqualTo(0x11));

        private void Actlu(byte lu) => Assert.That(Ru(Request(lu, Sscp, Sc(), 0x0D, 0x01))[0], Is.EqualTo(0x0D));

        private void PowerOn(byte lu)
        {
            _sna.Units[lu - 2].StationConnected(_client);
            Poll();
        }

        private void Bound()
        {
            Actpu();
            Actlu(Lu);
            PowerOn(Lu);
            Assert.That(Ru(Request(Lu, Plu, Sc(), DefaultBind)), Is.EqualTo(new byte[] { 0x31 }));
            _snf = 0;
        }

        private void Active()
        {
            Bound();
            Assert.That(Ru(Request(Lu, Plu, Sc(), 0xA0)), Is.EqualTo(new byte[] { 0xA0 }));
        }

        private byte[] Data(params byte[] stream)
        {
            _snf++;
            return One(Piu(0x2C, Lu, Plu, _snf, new byte[] { 0x03, 0x80, 0xA0 }, stream));
        }

        private byte[] Request(byte daf, byte oaf, byte[] rh, params byte[] ru) => One(Piu(0x2D, daf, oaf, 0, rh, ru));

        private byte[] One(byte[] piu)
        {
            List<byte[]> reply = Information(piu);
            Assert.That(reply.Count, Is.EqualTo(1), "one message back");
            return reply[0];
        }

        /// <summary>Send one information frame with the poll bit; give the information fields of the frames that came back.</summary>
        private List<byte[]> Information(byte[] piu)
        {
            int control = (_receiveNumber << 5) | (_sendNumber << 1) | 0x10;
            _sendNumber = (_sendNumber + 1) & 7;
            return Answer(Exchange(Frame((byte)control, piu)));
        }

        private List<byte[]> Poll() => Answer(Exchange(Frame((byte)((_receiveNumber << 5) | 0x11))));

        private int Unnumbered(byte control)
        {
            List<byte[]> frames = Exchange(Frame(control));
            Assert.That(frames.Count, Is.EqualTo(1));
            return frames[0][1];
        }

        private List<byte[]> Answer(List<byte[]> frames)
        {
            List<byte[]> information = new List<byte[]>();
            for (int i = 0; i < frames.Count; i++)
            {
                byte control = frames[i][1];
                if ((control & 0x01) != 0) continue;
                _receiveNumber = (_receiveNumber + 1) & 7;
                information.Add(frames[i].AsSpan(2).ToArray());
            }

            return information;
        }

        private static string Frame(byte control, params byte[] information)
        {
            SdlcBitSender sender = new SdlcBitSender(4096, false);
            sender.Begin();
            sender.Add(Address, control, information);
            return LineTests.Send(sender);
        }

        private List<byte[]> Exchange(string bits)
        {
            _line.SetControls(true, true, _time);
            while (!_line.ClearToSend(_time)) Bit(false, true);
            for (int i = 0; i < bits.Length; i++) Bit(true, bits[i] == '1');
            _line.SetControls(true, false, _time);
            SdlcBitReceiver receiver = new SdlcBitReceiver(4096, false);
            List<byte[]> frames = new List<byte[]>();
            long end = _time + 20_000_000;
            while (_time < end || _line.CarrierDetect)
            {
                bool before = _line.CarrierDetect;
                bool mark = Bit(false, true);
                if (!before && !_line.CarrierDetect) continue;
                if (receiver.Receive(mark)) frames.Add(receiver.Frame.ToArray());
            }

            return frames;
        }

        private bool Bit(bool sending, bool mark)
        {
            _time = _line.NextBit(_time);
            return _line.Bit(sending, mark, _time);
        }

        /// <summary>A TN3270 client that keeps what it is sent.</summary>
        private sealed class Client : IDisplayStationLink
        {
            public List<byte[]> Records { get; } = new List<byte[]>();

            public void SendRecord(ReadOnlySpan<byte> record) => Records.Add(record.ToArray());
        }
    }
}
