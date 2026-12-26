//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The TN3270E side of the server session (RFC 2355): the device-type and functions
    /// negotiation, the 5-byte header, RESPONSES, NVT-DATA, the fall back to plain TN3270, and
    /// what the session does with ATTN and SYS REQ arriving as telnet commands. The client side
    /// is played byte by byte as the RFC gives it.
    /// </summary>
    [TestFixture]
    public sealed class Tn3270ESessionTests
    {
        private const byte Iac = 255;
        private const byte Will = 251;
        private const byte Wont = 252;
        private const byte Do = 253;
        private const byte Dont = 254;
        private const byte Sb = 250;
        private const byte Se = 240;
        private const byte Eor = 239;
        private const byte Ip = 244;
        private const byte Brk = 243;
        private const byte TerminalType = 24;
        private const byte EorOption = 25;
        private const byte Binary = 0;
        private const byte Tn3270E = 40;

        // RFC 2355 section 3.
        private const byte Associate = 0;
        private const byte Connect = 1;
        private const byte DeviceType = 2;
        private const byte Functions = 3;
        private const byte IsCode = 4;
        private const byte Reason = 5;
        private const byte Reject = 6;
        private const byte Request = 7;
        private const byte Send = 8;
        private const byte Responses = 2;
        private const byte BindImage = 0;
        private const byte InvAssociate = 2;
        private const byte InvName = 3;
        private const byte InvDeviceType = 4;

        private List<byte> _out = null!;
        private Tn3270ServerSession _session = null!;
        private int _readyCount;
        private string? _failed;
        private List<byte[]> _records = null!;
        private List<string> _notices = null!;
        private List<string> _responses = null!;
        private int _cleared;

        [SetUp]
        public void SetUp() => Create(new Tn3270SessionOptions { OfferTn3270E = true, DeviceName = "0C0", ResourceName = "TSO" });

        [Test]
        public void A_display_offer_without_a_device_name_is_refused()
        {
            Assert.Throws<ArgumentException>(() => new Tn3270ServerSession(2, b => { }, new Tn3270SessionOptions { OfferTn3270E = true }));
        }

        [Test]
        public void The_rfc_2355_dialogue_reaches_3270_mode_with_responses()
        {
            ToDeviceType();
            Feed(Sub(DeviceType, Request, "IBM-3278-2", Connect, "0c0"));
            Assert.That(Take(), Is.EqualTo(Sub(DeviceType, IsCode, "IBM-3278-2", Connect, "0C0")), "section 7.1.4: IS type CONNECT device-name");

            Feed(Sub(Functions, Request, Responses, BindImage));
            Assert.That(Take(), Is.EqualTo(Sub(Functions, Request, Responses)), "BIND-IMAGE is SNA only (section 10.3): a REQUEST of what is supported");
            Assert.That(_session.In3270Mode, Is.False);

            Feed(Sub(Functions, IsCode, Responses));
            Assert.That(_session.In3270Mode, Is.True);
            Assert.That(_session.Tn3270E, Is.True);
            Assert.That(_session.Responses, Is.True);
            Assert.That(_session.DeviceType, Is.EqualTo("IBM-3278-2"));
            Assert.That(_readyCount, Is.EqualTo(1));
            Assert.That(_failed, Is.Null);
        }

        [Test]
        public void Connect_to_the_group_name_is_taken()
        {
            ToDeviceType();
            Feed(Sub(DeviceType, Request, "IBM-3278-2", Connect, "TSO"));
            Assert.That(Take(), Is.EqualTo(Sub(DeviceType, IsCode, "IBM-3278-2", Connect, "0C0")));
        }

        [TestCase("IBM-3278-2", Connect, "0C1", InvName)]
        [TestCase("IBM-3278-4", Connect, "0C0", InvDeviceType)]
        [TestCase("IBM-3287-1", Connect, "0C0", InvDeviceType)]
        [TestCase("IBM-3278-2", Associate, "0C0", InvAssociate)]
        public void A_device_type_request_this_station_cannot_take_is_rejected(string type, byte how, string name, byte reason)
        {
            ToDeviceType();
            Feed(Sub(DeviceType, Request, type, how, name));
            Assert.That(Take(), Is.EqualTo(Sub(DeviceType, Reject, Reason, reason)));
            Assert.That(_session.In3270Mode, Is.False);
        }

        [Test]
        public void A_printer_takes_associate_with_its_partner_display()
        {
            Create(new Tn3270SessionOptions { OfferTn3270E = true, DeviceName = "0C4", Printer = true, PartnerDisplay = "0C0" }, 1);
            ToDeviceType("IBM-3287-1");
            Feed(Sub(DeviceType, Request, "IBM-3287-1", Associate, "0C0"));
            Assert.That(Take(), Is.EqualTo(Sub(DeviceType, IsCode, "IBM-3287-1", Connect, "0C4")));
        }

        [Test]
        public void A_client_that_refuses_tn3270e_goes_on_in_plain_tn3270()
        {
            _session.Start();
            Take();
            Feed(new byte[] { Iac, Will, TerminalType });
            Take();
            Feed(TypeIs("IBM-3278-2"));
            Assert.That(Take(), Is.EqualTo(new byte[] { Iac, Do, Tn3270E }));
            Feed(new byte[] { Iac, Wont, Tn3270E });
            byte[] asked = Take();
            Assert.That(asked, Is.EqualTo(new byte[] { Iac, Do, EorOption, Iac, Will, EorOption, Iac, Do, Binary, Iac, Will, Binary }));
            Feed(new byte[] { Iac, Will, EorOption, Iac, Do, EorOption, Iac, Will, Binary, Iac, Do, Binary });
            Assert.That(_session.In3270Mode, Is.True);
            Assert.That(_session.Tn3270E, Is.False);
        }

        [Test]
        public void Records_carry_the_header_with_error_response_and_a_rising_sequence_number()
        {
            Negotiate();
            _session.SendRecord(new byte[] { 0xF5, 0xC3 });
            _session.SendRecord(new byte[] { 0xF1 });
            Assert.That(Take(), Is.EqualTo(new byte[]
            {
                0x00, 0x00, 0x01, 0x00, 0x00, 0xF5, 0xC3, Iac, Eor,
                0x00, 0x00, 0x01, 0x00, 0x01, 0xF1, Iac, Eor,
            }));
        }

        [Test]
        public void Inbound_3270_data_loses_its_header_and_always_response_is_answered()
        {
            Negotiate();
            Feed(new byte[] { 0x00, 0x00, 0x02, 0x00, 0x07, 0x7D, 0x40, 0x40, Iac, Eor });
            Assert.That(_records.Count, Is.EqualTo(1));
            Assert.That(_records[0], Is.EqualTo(new byte[] { 0x7D, 0x40, 0x40 }));
            Assert.That(Take(), Is.EqualTo(new byte[] { 0x02, 0x00, 0x00, 0x00, 0x07, 0x00, Iac, Eor }), "POSITIVE-RESPONSE, DEVICE-END (section 10.4.1)");
        }

        [Test]
        public void A_negative_response_and_err_cond_cleared_reach_the_device()
        {
            Negotiate();
            Feed(new byte[] { 0x02, 0x00, 0x01, 0x00, 0x03, 0x01, Iac, Eor });
            Feed(new byte[] { 0x06, 0x00, 0x00, 0x00, 0x00, Iac, Eor });
            Assert.That(_responses, Is.EqualTo(new[] { "False 1 3" }));
            Assert.That(_cleared, Is.EqualTo(1));
        }

        [Test]
        public void Nvt_data_is_dropped_and_the_session_is_ready_again_for_the_whole_screen()
        {
            Negotiate();
            Feed(new byte[] { 0x05, 0x00, 0x00, 0x00, 0x00, 0x41, 0x42, Iac, Eor });
            Assert.That(_records, Is.Empty);
            Assert.That(_readyCount, Is.EqualTo(2));
            Assert.That(_session.In3270Mode, Is.True);
        }

        [Test]
        public void Plain_tn3270_without_binary_leaves_3270_mode_and_asks_once_more()
        {
            Create(new Tn3270SessionOptions(), 2);
            PlainNegotiate();
            Assert.That(_readyCount, Is.EqualTo(1));
            Feed(new byte[] { Iac, Wont, Binary });
            Assert.That(_session.In3270Mode, Is.False);
            byte[] sent = Take();
            Assert.That(sent, Is.EqualTo(new byte[] { Iac, Dont, Binary, Iac, Do, Binary }), "acknowledge the WONT first, then ask again");
            Feed(new byte[] { Iac, Will, Binary });
            Assert.That(_session.In3270Mode, Is.True);
            Assert.That(_readyCount, Is.EqualTo(2));
        }

        [Test]
        public void Attn_and_break_are_noticed_and_change_nothing()
        {
            Negotiate();
            Feed(new byte[] { Iac, Ip, Iac, Brk });
            Assert.That(_notices.Count, Is.EqualTo(2));
            Assert.That(_notices[0], Does.Contain("C-10"));
            Assert.That(_session.In3270Mode, Is.True);
            Assert.That(Take(), Is.Empty);
        }

        private void Create(Tn3270SessionOptions options, int model = 2)
        {
            _out = new List<byte>();
            _readyCount = 0;
            _failed = null;
            _cleared = 0;
            _records = new List<byte[]>();
            _notices = new List<string>();
            _responses = new List<string>();
            _session = new Tn3270ServerSession(model, b => _out.AddRange(b.ToArray()), options);
            _session.Ready += t => _readyCount++;
            _session.Failed += r => _failed = r;
            _session.Notice += m => _notices.Add(m);
            _session.RecordReceived += r => _records.Add(r.ToArray());
            _session.ResponseReceived += (p, s, q) => _responses.Add(p + " " + s + " " + q);
            _session.ErrorConditionCleared += () => _cleared++;
        }

        /// <summary>Up to the server's SEND DEVICE-TYPE.</summary>
        private void ToDeviceType(string terminalType = "IBM-3278-2")
        {
            _session.Start();
            Assert.That(Take(), Is.EqualTo(new byte[] { Iac, Do, TerminalType }));
            Feed(new byte[] { Iac, Will, TerminalType });
            Take();
            Feed(TypeIs(terminalType));
            Assert.That(Take(), Is.EqualTo(new byte[] { Iac, Do, Tn3270E }), "TN3270E is offered first (RFC 2355 section 2)");
            Feed(new byte[] { Iac, Will, Tn3270E });
            Assert.That(Take(), Is.EqualTo(Sub(Send, DeviceType)), "section 7: SEND DEVICE-TYPE");
        }

        private void Negotiate()
        {
            ToDeviceType();
            Feed(Sub(DeviceType, Request, "IBM-3278-2", Connect, "0C0"));
            Feed(Sub(Functions, Request, Responses));
            Take();
            Assert.That(_session.Responses, Is.True);
        }

        private void PlainNegotiate()
        {
            _session.Start();
            Feed(new byte[] { Iac, Will, TerminalType });
            Feed(TypeIs("IBM-3278-2"));
            Feed(new byte[] { Iac, Will, EorOption, Iac, Do, EorOption, Iac, Will, Binary, Iac, Do, Binary });
            Take();
            Assert.That(_session.In3270Mode, Is.True);
        }

        private static byte[] TypeIs(string type)
        {
            List<byte> b = new List<byte> { Iac, Sb, TerminalType, 0 };
            b.AddRange(Encoding.ASCII.GetBytes(type));
            b.Add(Iac);
            b.Add(Se);
            return b.ToArray();
        }

        private static byte[] Sub(params object[] parts)
        {
            List<byte> b = new List<byte> { Iac, Sb, Tn3270E };
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is string text)
                {
                    b.AddRange(Encoding.ASCII.GetBytes(text));
                }
                else
                {
                    b.Add((byte)parts[i]);
                }
            }

            b.Add(Iac);
            b.Add(Se);
            return b.ToArray();
        }

        private void Feed(byte[] bytes) => _session.Feed(bytes);

        private byte[] Take()
        {
            byte[] bytes = _out.ToArray();
            _out.Clear();
            return bytes;
        }
    }
}
