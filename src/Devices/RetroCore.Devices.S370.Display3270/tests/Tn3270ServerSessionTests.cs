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
    /// The server side of plain TN3270 (RFC 1576 section 4) in memory: the negotiation of
    /// TERMINAL-TYPE (RFC 1091), EOR (RFC 885) and BINARY (RFC 856), and record framing.
    /// </summary>
    [TestFixture]
    public sealed class Tn3270ServerSessionTests
    {
        private const byte Iac = 255;
        private const byte Will = 251;
        private const byte Wont = 252;
        private const byte Do = 253;
        private const byte Sb = 250;
        private const byte Se = 240;
        private const byte Eor = 239;
        private const byte TerminalType = 24;
        private const byte EorOption = 25;
        private const byte Binary = 0;

        private List<byte> _out = null!;
        private Tn3270ServerSession _session = null!;
        private string? _ready;
        private string? _failed;
        private List<byte[]> _records = null!;

        [SetUp]
        public void SetUp()
        {
            _out = new List<byte>();
            _ready = null;
            _failed = null;
            _records = new List<byte[]>();
            _session = new Tn3270ServerSession(2, b => _out.AddRange(b.ToArray()));
            _session.Ready += t => _ready = t;
            _session.Failed += r => _failed = r;
            _session.RecordReceived += r => _records.Add(r.ToArray());
        }

        [Test]
        public void Start_asks_for_the_terminal_type()
        {
            _session.Start();
            Assert.That(Take(), Is.EqualTo(new byte[] { Iac, Do, TerminalType }));
        }

        [Test]
        public void The_rfc_1576_dialogue_reaches_3270_mode()
        {
            Negotiate("IBM-3278-2");
            Assert.That(_failed, Is.Null);
            Assert.That(_ready, Is.EqualTo("IBM-3278-2"));
            Assert.That(_session.In3270Mode, Is.True);
        }

        [TestCase("IBM-3279-2-E")]
        [TestCase("ibm-3278-2")]
        public void Other_spellings_of_model_2_are_taken(string type)
        {
            Negotiate(type);
            Assert.That(_session.In3270Mode, Is.True);
        }

        [TestCase("IBM-3278-4")]
        [TestCase("VT100")]
        [TestCase("IBM-3278-2-X")]
        public void A_terminal_type_that_is_not_the_configured_3270_model_fails(string type)
        {
            Negotiate(type);
            Assert.That(_session.In3270Mode, Is.False);
            Assert.That(_failed, Is.Not.Null);
        }

        [TestCase("IBM-3278-3", 3)]
        [TestCase("IBM-3278-4", 4)]
        [TestCase("IBM-3279-5-E", 5)]
        public void A_display_that_takes_the_client_model_runs_at_the_model_the_client_names(string type, int model)
        {
            // As a local 3270 on the reference mainframe emulator: any free display, at the client's model.
            _session = new Tn3270ServerSession(2, b => _out.AddRange(b.ToArray()), new Tn3270SessionOptions { TakeClientModel = true });
            _session.Failed += r => _failed = r;
            Negotiate(type);
            Assert.That(_failed, Is.Null);
            Assert.That(_session.In3270Mode, Is.True);
            Assert.That(_session.Model, Is.EqualTo(model));
        }

        [Test]
        public void A_client_that_will_not_send_its_terminal_type_fails()
        {
            _session.Start();
            Take();
            _session.Feed(new byte[] { Iac, Wont, TerminalType });
            Assert.That(_failed, Is.Not.Null);
        }

        [Test]
        public void Records_go_out_with_255_doubled_and_iac_eor_after()
        {
            Negotiate("IBM-3278-2");
            Take();
            _session.SendRecord(new byte[] { 0xF5, 0xC3, 0xFF, 0xC1 });
            Assert.That(Take(), Is.EqualTo(new byte[] { 0xF5, 0xC3, Iac, Iac, 0xC1, Iac, Eor }));
        }

        [Test]
        public void An_inbound_record_split_across_reads_arrives_whole()
        {
            Negotiate("IBM-3278-2");
            _session.Feed(new byte[] { 0x7D, 0x40 });
            _session.Feed(new byte[] { 0x5A, Iac, Iac, Iac });
            Assert.That(_records, Is.Empty);
            _session.Feed(new byte[] { Eor });
            Assert.That(_records.Count, Is.EqualTo(1));
            Assert.That(_records[0], Is.EqualTo(new byte[] { 0x7D, 0x40, 0x5A, 0xFF }));
        }

        [Test]
        public void Sending_before_3270_mode_is_refused()
        {
            Assert.Throws<InvalidOperationException>(() => _session.SendRecord(new byte[] { 0xF1 }));
        }

        /// <summary>Play the client side of RFC 1576 section 4, answering what the server sends.</summary>
        private void Negotiate(string type)
        {
            _session.Start();
            for (int round = 0; round < 10; round++)
            {
                byte[] got = Take();
                if (got.Length == 0)
                {
                    break;
                }

                List<byte> reply = new List<byte>();
                int i = 0;
                while (i < got.Length)
                {
                    Assert.That(got[i], Is.EqualTo(Iac), "only commands before 3270 mode");
                    byte verb = got[i + 1];
                    if (verb == Sb)
                    {
                        Assert.That(got[i + 2], Is.EqualTo(TerminalType));
                        Assert.That(got[i + 3], Is.EqualTo(1), "SEND");
                        reply.Add(Iac);
                        reply.Add(Sb);
                        reply.Add(TerminalType);
                        reply.Add(0);
                        reply.AddRange(Encoding.ASCII.GetBytes(type));
                        reply.Add(Iac);
                        reply.Add(Se);
                        i += 6;
                        continue;
                    }

                    byte option = got[i + 2];
                    i += 3;
                    Assert.That(option == TerminalType || option == EorOption || option == Binary, Is.True, "option " + option);
                    reply.Add(Iac);
                    reply.Add(verb == Do ? Will : Do);
                    reply.Add(option);
                }

                _session.Feed(reply.ToArray());
                if (_failed != null)
                {
                    return;
                }
            }
        }

        private byte[] Take()
        {
            byte[] bytes = _out.ToArray();
            _out.Clear();
            return bytes;
        }
    }
}
