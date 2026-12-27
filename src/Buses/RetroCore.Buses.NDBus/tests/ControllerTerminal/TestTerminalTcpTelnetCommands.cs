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
    /// Telnet commands a client sends on a terminal line are for the server. They must never reach
    /// the machine as typed characters.
    /// </summary>
    /// <remarks>
    /// Written 2026-12-11. RetroTerm sends the telnet keepalive "IAC NOP" (FF F1) every 240 seconds.
    /// The server passed both bytes on to SINTRAN as input: on a 7-bit line FF is DEL and F1 is "q",
    /// so a "q" appeared at the @ prompt by itself (byte trace on a D100 copy: client sent FF F1, the
    /// machine answered BEL and echoed "q"; the next command typed was then "QCHAT", NO SUCH FILE NAME).
    /// The rules tested here are RFC 854 (commands, "IAC IAC" for a data byte 255) and RFC 855
    /// (option negotiation and subnegotiation "IAC SB ... IAC SE").
    /// These tests use a real server and a real socket on the loopback address, the same calls the
    /// terminal ports make, like TestTerminalTcpEightBit.
    /// </remarks>
    [TestFixture]
    public class TestTerminalTcpTelnetCommands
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
        /// Sends one piece from the client and runs the server's clock until the server has read it,
        /// so the next piece arrives in a read of its own.
        /// </summary>
        private void SendAsOneRead(params byte[] piece)
        {
            long before = _server.GetReceivedBytes(DeviceId);
            _client.Send(piece);
            PumpUntil(() => _server.GetReceivedBytes(DeviceId) >= before + piece.Length,
                () => "the server read " + (_server.GetReceivedBytes(DeviceId) - before) + " of " + piece.Length + " byte(s)");
        }

        /// <summary>
        /// Runs the server's clock until the machine side has got the last byte of
        /// <paramref name="expected"/>, then says what the machine got, as hex.
        /// </summary>
        /// <remarks>
        /// Every case ends with a plain data byte that is in no other place in the case, so waiting
        /// for it shows all bytes before it have been handled, and a byte passed on by mistake shows
        /// up in front of it.
        /// </remarks>
        private string MachineGot(byte[] expected)
        {
            char last = (char)expected[expected.Length - 1];
            PumpUntil(() => _received.Length > 0 && _received[_received.Length - 1] == last,
                () => "the machine got [" + HexOfReceived() + "], waiting for it to end with " + ((int)last).ToString("X2"));
            return HexOfReceived();
        }

        private string HexOfReceived()
        {
            StringBuilder sb = new StringBuilder(_received.Length * 3);
            for (int i = 0; i < _received.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(((int)_received[i]).ToString("X2"));
            }
            return sb.ToString();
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

        /// <summary>
        /// Runs the server's clock until the client holds at least <paramref name="count"/> bytes, and
        /// returns the first <paramref name="count"/> of them.
        /// </summary>
        private byte[] ReadFromServer(int count)
        {
            PumpUntil(() => _client.Available >= count, () => "the client got " + _client.Available + " byte(s), wanted " + count);
            byte[] buf = new byte[count];
            int got = _client.Receive(buf, 0, count, SocketFlags.None);
            Assert.That(got, Is.EqualTo(count));
            return buf;
        }

        // ---- the keepalive ---------------------------------------------------------------------

        /// <summary>
        /// The defect as it was measured: the keepalive arrives alone, as a read of two bytes, and
        /// the next thing the user types follows later.
        /// </summary>
        [Test]
        public void Receive_KeepAliveAlone_IsNotTyped()
        {
            SendAsOneRead(0xFF, 0xF1);
            SendAsOneRead(0x43);

            Assert.That(MachineGot(new byte[] { 0x43 }), Is.EqualTo("43"));
        }

        /// <summary>
        /// The keepalive in the same read as typed characters, between them.
        /// </summary>
        [Test]
        public void Receive_KeepAliveBetweenCharacters_IsNotTyped()
        {
            _client.Send(new byte[] { 0x41, 0xFF, 0xF1, 0x42 });

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
        }

        /// <summary>
        /// The two bytes of the keepalive in two reads: the 255 ends one read, the command byte
        /// starts the next.
        /// </summary>
        [Test]
        public void Receive_KeepAliveSplitAcrossTwoReads_IsNotTyped()
        {
            SendAsOneRead(0x41, 0xFF);
            SendAsOneRead(0xF1, 0x42);

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
        }

        // ---- the other commands without an option byte (RFC 854) -------------------------------

        /// <summary>
        /// Each two-byte command is taken by the server: data mark, break, interrupt process, abort
        /// output, are you there, erase character, erase line, go ahead, and a stray end of
        /// subnegotiation.
        /// </summary>
        [TestCase(0xF0, TestName = "Receive_Command_F0_EndOfSubnegotiation_IsNotTyped")]
        [TestCase(0xF2, TestName = "Receive_Command_F2_DataMark_IsNotTyped")]
        [TestCase(0xF3, TestName = "Receive_Command_F3_Break_IsNotTyped")]
        [TestCase(0xF4, TestName = "Receive_Command_F4_InterruptProcess_IsNotTyped")]
        [TestCase(0xF5, TestName = "Receive_Command_F5_AbortOutput_IsNotTyped")]
        [TestCase(0xF6, TestName = "Receive_Command_F6_AreYouThere_IsNotTyped")]
        [TestCase(0xF7, TestName = "Receive_Command_F7_EraseCharacter_IsNotTyped")]
        [TestCase(0xF8, TestName = "Receive_Command_F8_EraseLine_IsNotTyped")]
        [TestCase(0xF9, TestName = "Receive_Command_F9_GoAhead_IsNotTyped")]
        public void Receive_TwoByteCommand_IsNotTyped(int command)
        {
            _client.Send(new byte[] { 0x41, 0xFF, (byte)command, 0x42 });

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
        }

        // ---- option negotiation in the middle of input (RFC 855) -------------------------------

        /// <summary>
        /// "IAC DO terminal-type" between typed characters: the three bytes are not typed, and the
        /// server answers "IAC WONT terminal-type", the same answer it gives at the start of a read.
        /// </summary>
        [Test]
        public void Receive_OptionRequestBetweenCharacters_IsAnsweredAndNotTyped()
        {
            _client.Send(new byte[] { 0x41, 0xFF, 0xFD, 0x18, 0x42 });

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
            Assert.That(Hex(ReadFromServer(3)), Is.EqualTo("FF FC 18"));
        }

        /// <summary>
        /// An option request cut in three reads: 255, the verb, the option.
        /// </summary>
        [Test]
        public void Receive_OptionRequestSplitAcrossReads_IsAnsweredAndNotTyped()
        {
            SendAsOneRead(0x41, 0xFF);
            SendAsOneRead(0xFD);
            SendAsOneRead(0x18, 0x42);

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
            Assert.That(Hex(ReadFromServer(3)), Is.EqualTo("FF FC 18"));
        }

        /// <summary>
        /// A subnegotiation (here a window size report, 80 by 24) is skipped up to its end mark.
        /// </summary>
        [Test]
        public void Receive_Subnegotiation_IsNotTyped()
        {
            _client.Send(new byte[] { 0x41, 0xFF, 0xFA, 0x1F, 0x00, 0x50, 0x00, 0x18, 0xFF, 0xF0, 0x42 });

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
        }

        /// <summary>
        /// Inside a subnegotiation a doubled 255 is a value, not the end mark: the skipping goes on
        /// to the real end mark.
        /// </summary>
        [Test]
        public void Receive_SubnegotiationWithDoubled255_IsSkippedToItsEndMark()
        {
            _client.Send(new byte[] { 0x41, 0xFF, 0xFA, 0x1F, 0xFF, 0xFF, 0x50, 0xFF, 0xF0, 0x42 });

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
        }

        /// <summary>
        /// A subnegotiation cut across reads, the cut between the 255 and the end mark.
        /// </summary>
        [Test]
        public void Receive_SubnegotiationSplitAcrossReads_IsNotTyped()
        {
            SendAsOneRead(0x41, 0xFF, 0xFA, 0x1F, 0x00, 0x50);
            SendAsOneRead(0x00, 0x18, 0xFF);
            SendAsOneRead(0xF0, 0x42);

            Assert.That(MachineGot(new byte[] { 0x41, 0x42 }), Is.EqualTo("41 42"));
        }

        // ---- the padding NUL after CR ----------------------------------------------------------

        /// <summary>
        /// A telnet client sends a bare carriage return as CR NUL, and the server drops that NUL.
        /// A keepalive that arrives between the CR and the NUL, each in a read of its own, must not
        /// make the NUL reach the machine.
        /// </summary>
        [Test]
        public void Receive_KeepAliveBetweenCrAndItsPaddingNul_NulIsStillDropped()
        {
            SendAsOneRead(0x41, 0x0D);
            SendAsOneRead(0xFF, 0xF1);
            SendAsOneRead(0x00);
            SendAsOneRead(0x42);

            Assert.That(MachineGot(new byte[] { 0x41, 0x0D, 0x42 }), Is.EqualTo("41 0D 42"));
        }

        // ---- data byte 255 still works ---------------------------------------------------------

        /// <summary>
        /// A doubled 255 cut across two reads is one data byte 255.
        /// </summary>
        [Test]
        public void Receive_Doubled255SplitAcrossTwoReads_IsOneDataByte()
        {
            SendAsOneRead(0x41, 0xFF);
            SendAsOneRead(0xFF, 0x42);

            Assert.That(MachineGot(new byte[] { 0x41, 0xFF, 0x42 }), Is.EqualTo("41 FF 42"));
        }

        /// <summary>
        /// A keepalive right after a doubled 255: one data byte 255, then nothing from the keepalive.
        /// </summary>
        [Test]
        public void Receive_Doubled255ThenKeepAlive_IsOneDataByte()
        {
            _client.Send(new byte[] { 0xFF, 0xFF, 0xFF, 0xF1, 0x42 });

            Assert.That(MachineGot(new byte[] { 0xFF, 0x42 }), Is.EqualTo("FF 42"));
        }
    }
}
