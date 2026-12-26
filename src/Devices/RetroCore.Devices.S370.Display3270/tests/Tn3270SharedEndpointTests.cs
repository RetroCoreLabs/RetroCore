//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// A display station offered through the shared serial server (serial-port-shared-server-design.md,
    /// "3270 terminals"): the server already asked the client for its terminal type; the station's
    /// own TN3270 negotiation goes on from there without asking again, the client reaches the device,
    /// one client at a time, and a client leaving frees the station. Also the busy message.
    /// </summary>
    [TestFixture]
    public sealed class Tn3270SharedEndpointTests
    {
        private const byte Iac = 255;
        private const byte Will = 251;
        private const byte Wont = 252;
        private const byte Do = 253;
        private const byte Dont = 254;
        private const byte Sb = 250;
        private const byte Se = 240;
        private const byte Eor = 239;
        private const byte TerminalType = 24;

        // What the shared server sends while asking (RFC 1091): DO TERMINAL-TYPE, then SB SEND.
        private static readonly byte[] ServerAsked = { Iac, Do, TerminalType, Iac, Sb, TerminalType, 1, Iac, Se };

        private long _now;

        [Test]
        public void Any_display_station_can_have_an_endpoint_of_its_own()
        {
            Ibm3270Display display = new Ibm3270Display(new Ibm3270Settings { UseSharedServer = true });
            Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(display, 4, "SNA", false, "660-020-02");
            Assert.That(endpoint.Station, Is.SameAs(display));
            Assert.That(endpoint.Kind, Is.EqualTo(Tn3270SharedEndpoint.Kind3270));
            Assert.That(endpoint.Model, Is.EqualTo(4));
            Assert.That(endpoint.Group, Is.EqualTo("SNA"));
            Assert.That(endpoint.Address, Is.EqualTo("660-020-02"));
            Assert.That(Assert.Throws<InvalidOperationException>(() => _ = endpoint.Device)!.Message, Does.Contain("Station"));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new Tn3270SharedEndpoint(display, 1, string.Empty, false, "x"));
        }

        [Test]
        public void A_read_buffer_reply_becomes_a_write_that_puts_it_back()
        {
            // AID, cursor at address 1, then the buffer from address 0: A, B.
            byte[] write = Ibm3270Records.FullWrite(Command3270.EraseWrite, 0x02, new byte[] { 0x60, 0x40, 0xC1, 0xC1, 0xC2 }, 1920);
            Assert.That(write, Is.EqualTo(new byte[] { 0xF5, 0x02, 0x11, 0x40, 0x40, 0xC1, 0xC2, 0x11, 0x40, 0xC1, 0x13 }));
        }

        [Test]
        public void The_negotiation_goes_on_without_asking_again_and_the_client_reaches_the_device()
        {
            Ibm3270Display device = new Ibm3270Display(new Ibm3270Settings { UseSharedServer = true });
            Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(device, new Ibm3270Settings { UseSharedServer = true }, "0C0");
            FakeClient client = new FakeClient();

            IBlockTerminalSession? session = endpoint.TryConnect(Request("IBM-3278-2@0C0"), client);
            Assert.That(session, Is.Not.Null);
            Assert.That(endpoint.IsBusy, Is.True);
            Assert.That(endpoint.Holder, Is.EqualTo("tn3270 from test"));

            // The station asks for EOR and BINARY both ways - and NOT for the terminal type again,
            // which the shared server already did.
            byte[] first = client.WaitFor(12);
            Assert.That(Contains(first, new byte[] { Iac, Do, TerminalType }), Is.False, "the terminal type is not asked twice");
            Assert.That(Contains(first, new byte[] { Iac, Sb, TerminalType }), Is.False, "the terminal type is not asked twice");

            session!.Feed(Answers(first));
            Pump(device);
            Assert.That(device.StationAttached, Is.True, "in 3270 mode the device has its station");

            // The device sends its whole screen to the new station: an Erase/Write record.
            Assert.That(SpinUntil(() => Contains(client.Snapshot(), new byte[] { Iac, Eor }), 2000), Is.True, "a record reached the client");

            session.ClientGone();
            Pump(device);
            Assert.That(endpoint.IsBusy, Is.False, "the station is free again");
            Assert.That(device.StationAttached, Is.False, "the device no longer has a station");
        }

        [Test]
        public void The_greeting_gets_both_addresses_the_shared_server_read_off_the_connection()
        {
            // The greeting screen's "Server" and "client" lines (Ibm3270Greeting): a client through
            // the shared port showed "Server : not known" and the client's address without its port.
            Ibm3270Settings settings = new Ibm3270Settings { UseSharedServer = true };
            Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(new Ibm3270Display(settings), settings, "0C0");
            FakeClient client = new FakeClient { ServerEndPoint = "127.0.0.1:3271", ClientEndPoint = "127.0.0.1:51234" };

            IDisplayStationPeer? peer = endpoint.TryConnect(Request("IBM-3278-2@0C0"), client) as IDisplayStationPeer;
            Assert.That(peer, Is.Not.Null);
            Assert.That(peer!.ServerEndPoint, Is.EqualTo("127.0.0.1:3271"));
            Assert.That(peer.ClientEndPoint, Is.EqualTo("127.0.0.1:51234"));
            ((IBlockTerminalSession)peer).ClientGone();

            // A connection that does not know them: the address from the server's text, no server.
            FakeClient plain = new FakeClient();
            IDisplayStationPeer? old = endpoint.TryConnect(Request("IBM-3278-2@0C0"), plain) as IDisplayStationPeer;
            Assert.That(old, Is.Not.Null);
            Assert.That(old!.ServerEndPoint, Is.Empty);
            Assert.That(old.ClientEndPoint, Is.EqualTo("test"));
            ((IBlockTerminalSession)old).ClientGone();
        }

        [Test]
        public void A_second_client_is_not_given_a_station_that_has_one()
        {
            Ibm3270Settings settings = new Ibm3270Settings { UseSharedServer = true };
            Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(new Ibm3270Display(settings), settings, "0C0");
            Assert.That(endpoint.TryConnect(Request("IBM-3278-2"), new FakeClient()), Is.Not.Null);
            Assert.That(endpoint.TryConnect(Request("IBM-3278-2"), new FakeClient()), Is.Null);
        }

        [Test]
        public void The_busy_message_reaches_the_clients_screen_and_the_client_is_ended()
        {
            Ibm3270Settings settings = new Ibm3270Settings { UseSharedServer = true };
            Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(new Ibm3270Display(settings), settings, "0C0");
            FakeClient client = new FakeClient();

            IBlockTerminalSession session = endpoint.ShowMessage(Request("IBM-3278-2"), client, "ALL BUSY");
            Assert.That(endpoint.IsBusy, Is.False, "a message does not take the station");
            session.Feed(Answers(client.WaitFor(12)));

            Assert.That(SpinUntil(() => client.Closed, 2000), Is.True, "the client is ended after the message");
            byte[] expected = Tn3270SharedEndpoint.MessageRecord("ALL BUSY");
            Assert.That(expected[0], Is.EqualTo(Command3270.EraseWrite));
            Assert.That(Contains(client.Snapshot(), expected), Is.True, "the Erase/Write with the message, in code page 037");
            Assert.That(expected[2], Is.EqualTo((byte)0xC1), "'A' is C1 in code page 037");
            session.ClientGone();
        }

        [Test]
        public void A_negotiation_that_disagrees_with_what_the_server_sent_fails_instead_of_guessing()
        {
            Ibm3270Settings settings = new Ibm3270Settings { UseSharedServer = true };
            Tn3270SharedEndpoint endpoint = new Tn3270SharedEndpoint(new Ibm3270Display(settings), settings, "0C0");
            string? notice = null;
            endpoint.Notice += m => notice = m;
            FakeClient client = new FakeClient();

            // The "server" claims it sent DO ECHO, which the station's negotiation never sends.
            BlockTerminalRequest wrong = new BlockTerminalRequest("IBM-3278-2", "IBM-3278-2", 2, false, string.Empty,
                new byte[] { Iac, Do, 1 }, Array.Empty<byte>());
            endpoint.TryConnect(wrong, client);
            Assert.That(client.Closed, Is.True);
            Assert.That(notice, Does.Contain("no longer agree"));
        }

        [Test]
        public void The_session_options_keep_the_old_behaviour_by_default()
        {
            Tn3270SessionOptions options = new Tn3270SessionOptions();
            Assert.That(options.AcceptExtended, Is.True);
            Assert.That(options.AllowSelector, Is.False);
            Assert.That(options.UnnamedModel, Is.EqualTo(0));
        }

        private static BlockTerminalRequest Request(string type)
        {
            List<byte> received = new List<byte> { Iac, Will, TerminalType, Iac, Sb, TerminalType, 0 };
            received.AddRange(Encoding.ASCII.GetBytes(type));
            received.Add(Iac);
            received.Add(Se);
            int at = type.IndexOf('@');
            string baseType = at >= 0 ? type.Substring(0, at) : type;
            return new BlockTerminalRequest(type, baseType, 2, false, at >= 0 ? type.Substring(at + 1) : string.Empty, ServerAsked, received.ToArray());
        }

        // The client agrees to every DO and WILL the station sends.
        private static byte[] Answers(byte[] got)
        {
            List<byte> reply = new List<byte>();
            for (int i = 0; i + 2 < got.Length; i++)
            {
                if (got[i] != Iac) continue;
                byte verb = got[i + 1];
                if (verb != Do && verb != Will && verb != Dont && verb != Wont) continue;
                reply.Add(Iac);
                reply.Add(verb == Do ? Will : verb == Will ? Do : verb == Dont ? Wont : Dont);
                reply.Add(got[i + 2]);
                i += 2;
            }

            return reply.ToArray();
        }

        private static bool Contains(byte[] haystack, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= haystack.Length; i++)
            {
                if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return true;
            }

            return false;
        }

        private static bool SpinUntil(Func<bool> condition, int timeoutMs)
        {
            int waited = 0;
            while (!condition() && waited < timeoutMs)
            {
                Thread.Sleep(10);
                waited += 10;
            }

            return condition();
        }

        private void Pump(Ibm3270Display device)
        {
            for (int i = 0; i < 4; i++)
            {
                _now += 1000;
                device.Clock(new SchedulerTick(_now, 0));
            }
        }

        /// <summary>The shared server's connection to a client, in memory.</summary>
        private sealed class FakeClient : IBlockTerminalClient
        {
            private readonly object _lock = new object();
            private readonly List<byte> _written = new List<byte>();
            private volatile bool _closed;

            public string Holder => "tn3270 from test";

            public string ServerEndPoint { get; set; } = string.Empty;

            public string ClientEndPoint { get; set; } = string.Empty;

            public bool Closed => _closed;

            public void Write(ReadOnlySpan<byte> bytes)
            {
                lock (_lock)
                {
                    _written.AddRange(bytes.ToArray());
                }
            }

            public void Close() => _closed = true;

            public byte[] Snapshot()
            {
                lock (_lock)
                {
                    return _written.ToArray();
                }
            }

            // Waits until at least 'count' bytes were written (the sender thread writes them), then takes them all.
            public byte[] WaitFor(int count)
            {
                SpinUntil(() => Snapshot().Length >= count, 2000);
                lock (_lock)
                {
                    byte[] bytes = _written.ToArray();
                    _written.Clear();
                    return bytes;
                }
            }
        }
    }
}
