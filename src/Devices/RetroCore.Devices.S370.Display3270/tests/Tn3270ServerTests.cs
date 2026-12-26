//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Network;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Telnet;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.Display3270.Tests
{
    /// <summary>
    /// The whole way over a real socket on the loopback address, port chosen by the system:
    /// a TN3270 client connects, negotiates, gets the screen, presses Enter, and the device
    /// raises Attention.
    /// </summary>
    [TestFixture]
    public sealed class Tn3270ServerTests
    {
        private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

        [Test]
        public void A_tn3270_client_over_loopback_gets_the_screen_and_its_enter_raises_attention()
        {
            Ibm3270Settings settings = new Ibm3270Settings { Port = 0, ListenAddress = "127.0.0.1" };
            Ibm3270Display device = new Ibm3270Display(settings);
            using Tn3270Server server = new Tn3270Server(device, settings);
            server.Start();
            Assert.That(server.LocalPort, Is.GreaterThan(0));

            using TcpClient tcp = new TcpClient();
            tcp.Connect("127.0.0.1", server.LocalPort);
            tcp.ReceiveTimeout = (int)Deadline.TotalMilliseconds;
            NetworkStream stream = tcp.GetStream();
            Client client = new Client(stream);

            long now = 0;
            Stopwatch clock = Stopwatch.StartNew();

            // Negotiate, wait until the display is on, then the program writes a screen.
            while (!device.StationAttached)
            {
                Assert.That(clock.Elapsed, Is.LessThan(Deadline), "the station never came on");
                if (tcp.Available > 0)
                {
                    client.ReadSome();
                }

                device.Clock(new SchedulerTick(now, 0));
            }

            Assert.That(device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
            device.ClearPendingStatus();
            Run(device, Ibm3274Command.EraseWrite, new byte[] { 0xC3, Order3270.StartField, 0x40, Order3270.InsertCursor });
            while (client.Records.Count < 2)
            {
                Assert.That(clock.Elapsed, Is.LessThan(Deadline), "no screen arrived");
                if (tcp.Available > 0)
                {
                    client.ReadSome();
                }

                now += 1000;
                device.Clock(new SchedulerTick(now, 0));
            }

            Assert.That(device.StationAttached, Is.True);
            Assert.That(client.Records[0][0], Is.EqualTo(Command3270.EraseWrite));
            Assert.That(client.Terminal.IsFieldAttribute(0), Is.True);

            // The operator types and presses Enter.
            Assert.That(client.Terminal.Type('H'), Is.True);
            Assert.That(client.Terminal.Type('I'), Is.True);
            client.PressEnter();
            while (device.PendingStatus == S370UnitStatus.None)
            {
                Assert.That(clock.Elapsed, Is.LessThan(Deadline), "no attention");
                now += 1000;
                device.Clock(new SchedulerTick(now, 0));
                if (tcp.Available > 0)
                {
                    client.ReadSome();
                }
            }

            Assert.That(device.PendingStatus, Is.EqualTo(S370UnitStatus.Attention));
            device.ClearPendingStatus();
            FakeDataPath read = new FakeDataPath(Array.Empty<byte>());
            Run(device, Ibm3274Command.ReadModified, read);
            byte[] got = read.Input.ToArray();
            Assert.That(got[0], Is.EqualTo(Aid.Enter));
            Assert.That(got[got.Length - 2], Is.EqualTo(0xC8), "H");
            Assert.That(got[got.Length - 1], Is.EqualTo(0xC9), "I");
        }

        [Test]
        public void A_network_cards_name_listens_on_that_cards_addresses()
        {
            // Windows' own loopback card is always up and holds 127.0.0.1 only, so naming it
            // listens on this computer and nothing goes on the network.
            string? loopbackCard = null;
            List<HostNetworkCard> cards = HostListenAddresses.Cards();
            for (int i = 0; i < cards.Count && loopbackCard == null; i++)
            {
                if (cards[i].Addresses.Count == 1 && IPAddress.IsLoopback(cards[i].Addresses[0])) loopbackCard = cards[i].Name;
            }
            Assert.That(loopbackCard, Is.Not.Null, "no network card holding only 127.0.0.1 is up");

            Ibm3270Settings settings = new Ibm3270Settings { Port = 0, ListenAddress = loopbackCard! };
            using Tn3270Server server = new Tn3270Server(new Ibm3270Display(settings), settings);
            server.Start();
            using TcpClient client = new TcpClient();
            client.Connect(IPAddress.Loopback, server.LocalPort);
            Assert.That(client.Connected, Is.True);
        }

        [Test]
        public void A_listen_value_that_is_no_word_card_or_address_is_refused_naming_the_cards()
        {
            // The settings are checked when the server is made, before anything listens.
            Ibm3270Settings settings = new Ibm3270Settings { Port = 0, ListenAddress = "no-such-card-xyz" };
            Ibm3270Display device = new Ibm3270Display(new Ibm3270Settings { Port = 0, ListenAddress = "local" });
            FormatException? ex = Assert.Throws<FormatException>(() => new Tn3270Server(device, settings).Dispose());
            Assert.That(ex!.Message, Does.Contain("no-such-card-xyz").And.Contain("cards now:"));
        }

        [Test]
        public void A_taken_port_fails_at_start_and_no_other_port_is_tried()
        {
            // This computer only: the test is about the port, and must not open one on the network.
            Ibm3270Settings first = new Ibm3270Settings { Port = 0, ListenAddress = "local" };
            using Tn3270Server one = new Tn3270Server(new Ibm3270Display(first), first);
            one.Start();
            Ibm3270Settings second = new Ibm3270Settings { Port = one.LocalPort, ListenAddress = "local" };
            using Tn3270Server two = new Tn3270Server(new Ibm3270Display(second), second);
            Assert.Throws<SocketException>(two.Start);
        }

        private static S370UnitStatus Run(Ibm3270Display device, byte command, byte[] output) =>
            Run(device, command, new FakeDataPath(output));

        /// <summary>
        /// Select and execute one command as the channel would: the channel takes the ending
        /// status; a write's Device End then follows after its buffer transfer (GA23-0061-2 page
        /// 3-7), which is ticked for and taken here.
        /// </summary>
        private static S370UnitStatus Run(Ibm3270Display device, byte command, FakeDataPath path)
        {
            Assert.That(device.Select(command), Is.EqualTo(S370UnitStatus.None));
            S370UnitStatus ending = device.Execute(command, path, out _);
            device.StatusTaken(ending, false);
            if ((ending & S370UnitStatus.DeviceEnd) == 0)
            {
                device.Clock(new SchedulerTick(0, 0));
                Assert.That(device.PendingStatus, Is.EqualTo(S370UnitStatus.DeviceEnd));
                device.ClearPendingStatus();
                ending |= S370UnitStatus.DeviceEnd;
            }

            return ending;
        }

        /// <summary>
        /// A small TN3270 client for the test: agrees to TERMINAL-TYPE (as IBM-3278-2), EOR and
        /// BINARY, keeps a screen model, answers Read Buffer, and sends Enter.
        /// </summary>
        private sealed class Client : ITelnetReaderHandler
        {
            private readonly NetworkStream _stream;
            private readonly TelnetReader _reader;
            private readonly List<byte> _record = new List<byte>();
            private byte[] _lastInbound = Array.Empty<byte>();

            public Client(NetworkStream stream)
            {
                _stream = stream;
                _reader = new TelnetReader(this);
                Terminal = new ScreenModel(24, 80, 24, 80);
                Terminal.InboundRecord += r => _lastInbound = r.ToArray();
            }

            public ScreenModel Terminal { get; }

            public List<byte[]> Records { get; } = new List<byte[]>();

            public void ReadSome()
            {
                byte[] buffer = new byte[4096];
                int n = _stream.Read(buffer, 0, buffer.Length);
                Assert.That(n, Is.GreaterThan(0), "server closed");
                _reader.Feed(buffer.AsSpan(0, n));
            }

            public void PressEnter()
            {
                Assert.That(Terminal.Attention(Aid.Enter), Is.True);
                SendRecord(_lastInbound);
            }

            public void OnData(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    _record.Add(data[i]);
                }
            }

            public void OnEndOfRecord()
            {
                byte[] record = _record.ToArray();
                _record.Clear();
                Records.Add(record);
                _lastInbound = Array.Empty<byte>();
                Terminal.ProcessOutbound(record);
                if (record.Length == 1 && record[0] == Command3270.ReadBuffer)
                {
                    SendRecord(_lastInbound);
                }
            }

            public void OnNegotiation(byte verb, byte option)
            {
                ArrayBufferWriter<byte> w = new ArrayBufferWriter<byte>();
                if (verb == TelnetCommand.Do)
                {
                    TelnetEncoder.WriteNegotiation(w, TelnetCommand.Will, option);
                }
                else if (verb == TelnetCommand.Will)
                {
                    TelnetEncoder.WriteNegotiation(w, TelnetCommand.Do, option);
                }

                Write(w);
            }

            public void OnSubnegotiation(byte option, ReadOnlySpan<byte> parameters)
            {
                ArrayBufferWriter<byte> w = new ArrayBufferWriter<byte>();
                byte[] type = Encoding.ASCII.GetBytes("\0IBM-3278-2");
                TelnetEncoder.WriteSubnegotiation(w, TelnetOption.TerminalType, type);
                Write(w);
            }

            public void OnCommand(byte command)
            {
            }

            private void SendRecord(byte[] record)
            {
                ArrayBufferWriter<byte> w = new ArrayBufferWriter<byte>();
                TelnetEncoder.WriteData(w, record);
                TelnetEncoder.WriteCommand(w, TelnetCommand.EndOfRecord);
                Write(w);
            }

            private void Write(ArrayBufferWriter<byte> w)
            {
                if (w.WrittenCount > 0)
                {
                    _stream.Write(w.WrittenSpan);
                }
            }
        }
    }
}
