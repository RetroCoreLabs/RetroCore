//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Buses.NDBus.Network;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Machines.ND100.Tests.ControllerTerminal
{
    /// <summary>
    /// The TCP (telnet) side of a terminal line must carry all eight bits of a character, in both
    /// directions.
    /// </summary>
    /// <remarks>
    /// Written 2026-12-04. NOTIS-BG on an 8-bit SINTRAN line sends control bytes above 127 (seen on
    /// the screen as a question mark in front of every command, for example <c>?2;7m</c>). The server
    /// turned its send buffer into bytes with the ASCII converter, and that converter replaces every
    /// character above 127 with a question mark (0x3F). The same converter was used on the way in.
    /// These tests use a real server and a real socket on the loopback address, the same calls the
    /// terminal ports make (ConnectionManager: <c>StartServer("", port, max)</c> and
    /// <c>SendData(deviceId, char)</c>).
    /// </remarks>
    [TestFixture]
    public class TestTerminalTcpEightBit
    {
        const int DeviceId = 7;

        NetworkServer _server = null!;
        Socket _client = null!;
        StringBuilder _received = null!;

        [SetUp]
        public void Setup()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _received = new StringBuilder();

            int port = FindFreePort();
            _server = new NetworkServer();
            _server.SetHelloMessage("HELLO");
            _server.OnConnected += ci => { ci.Handled = true; ci.DeviceIDReference = DeviceId; ci.DeviceInfo = "TEST"; };
            _server.OnDisConnected += ci => { };
            _server.OnReceivedString += (ci, data) => _received.Append(data);
            Assert.That(_server.StartServer("127.0.0.1", port, 2), Is.True);

            _client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            _client.NoDelay = true;
            _client.Connect(IPAddress.Loopback, port);

            // Let the server accept, then throw away its greeting and its telnet option bytes.
            PumpUntil(() => _server.ClientCount() == 1, () => "the server never accepted the client");
            DrainClient();
        }

        [TearDown]
        public void TearDown()
        {
            _client?.Dispose();
            // The server has no stop call; dropping the client makes it free the connection.
            for (int i = 0; i < 50 && _server.ClientCount() > 0; i++)
            {
                _server.ClockTick();
                Thread.Sleep(2);
            }
        }

        /// <summary>
        /// Asks the system for a TCP port nobody uses right now.
        /// </summary>
        private static int FindFreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>
        /// Runs the server's clock until the condition holds; fails the test after two seconds with the
        /// text <paramref name="failText"/> gives at that moment.
        /// </summary>
        private void PumpUntil(Func<bool> done, Func<string> failText)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(2);
            while (!done())
            {
                if (DateTime.UtcNow > deadline) Assert.Fail(failText());
                _server.ClockTick();
                Thread.Sleep(1);
            }
        }

        /// <summary>
        /// Reads and drops everything the server has sent so far (greeting, option bytes).
        /// Done when nothing new has arrived for 100 ms of server clock.
        /// </summary>
        private void DrainClient()
        {
            byte[] scratch = new byte[512];
            DateTime quietSince = DateTime.UtcNow;
            while ((DateTime.UtcNow - quietSince).TotalMilliseconds < 100)
            {
                _server.ClockTick();
                if (_client.Available > 0)
                {
                    _client.Receive(scratch, 0, Math.Min(scratch.Length, _client.Available), SocketFlags.None);
                    quietSince = DateTime.UtcNow;
                }
                Thread.Sleep(1);
            }
        }

        /// <summary>
        /// Runs the server's clock until the client holds exactly-or-more than <paramref name="count"/>
        /// bytes, and returns the first <paramref name="count"/> of them.
        /// </summary>
        private byte[] ReadFromServer(int count)
        {
            PumpUntil(() => _client.Available >= count, () => "the client got " + _client.Available + " byte(s), wanted " + count);
            byte[] buf = new byte[count];
            int got = _client.Receive(buf, 0, count, SocketFlags.None);
            Assert.That(got, Is.EqualTo(count));
            return buf;
        }

        private static string Hex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 3);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(bytes[i].ToString("X2"));
            }
            return sb.ToString();
        }

        // ---- machine to terminal ---------------------------------------------------------------

        /// <summary>
        /// Defect: every character above 127 left the server as 0x3F, a question mark.
        /// 0x9B is the one-byte control sequence introducer NOTIS-BG sends on an 8-bit line.
        /// </summary>
        [Test]
        public void Send_BytesAbove127_ReachTheClientUnchanged()
        {
            byte[] values = { 0x41, 0x9B, 0x80, 0xE6, 0xFE, 0x7F };

            for (int i = 0; i < values.Length; i++)
                Assert.That(_server.SendData(DeviceId, (char)values[i]), Is.True);

            Assert.That(Hex(ReadFromServer(values.Length)), Is.EqualTo(Hex(values)));
        }

        /// <summary>
        /// On a telnet connection the byte 255 means "a command follows". A data byte 255 is sent
        /// twice so the client takes it as data (RFC 854, "IAC IAC").
        /// </summary>
        [Test]
        public void Send_DataByte255_IsSentTwice()
        {
            _server.SendData(DeviceId, (char)0x41);
            _server.SendData(DeviceId, (char)0xFF);
            _server.SendData(DeviceId, (char)0x42);

            Assert.That(Hex(ReadFromServer(4)), Is.EqualTo("41 FF FF 42"));
        }

        /// <summary>
        /// Plain 7-bit text is the old behaviour and must not change.
        /// </summary>
        [Test]
        public void Send_SevenBitText_Unchanged()
        {
            string text = "ENTER \r\n";
            for (int i = 0; i < text.Length; i++)
                _server.SendData(DeviceId, text[i]);

            Assert.That(Encoding.ASCII.GetString(ReadFromServer(text.Length)), Is.EqualTo(text));
        }

        // ---- terminal to machine ---------------------------------------------------------------

        /// <summary>
        /// Defect: every byte above 127 typed at the terminal reached the machine as a question mark.
        /// </summary>
        [Test]
        public void Receive_BytesAbove127_ReachTheMachineUnchanged()
        {
            byte[] values = { 0x41, 0x9B, 0xE6, 0x80, 0x7F };

            _client.Send(values);
            PumpUntil(() => _received.Length >= values.Length, () => "the server passed on " + _received.Length + " character(s)");

            byte[] got = new byte[_received.Length];
            for (int i = 0; i < got.Length; i++)
            {
                Assert.That((int)_received[i], Is.LessThan(256), "one character per byte");
                got[i] = (byte)_received[i];
            }
            Assert.That(Hex(got), Is.EqualTo(Hex(values)));
        }

        /// <summary>
        /// A data byte 255 arrives from a telnet client as two bytes 255 (RFC 854); the machine gets one.
        /// </summary>
        [Test]
        public void Receive_DoubledByte255_IsOneDataByte()
        {
            byte[] wire = { 0x41, 0xFF, 0xFF, 0x42 };

            _client.Send(wire);
            PumpUntil(() => _received.Length >= 3, () => "the server passed on " + _received.Length + " character(s)");

            Assert.That(_received.Length, Is.EqualTo(3));
            Assert.That((int)_received[0], Is.EqualTo(0x41));
            Assert.That((int)_received[1], Is.EqualTo(0xFF));
            Assert.That((int)_received[2], Is.EqualTo(0x42));
        }
    }
}
