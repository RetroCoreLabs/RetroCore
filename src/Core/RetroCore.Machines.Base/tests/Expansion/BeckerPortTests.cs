//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using RetroCore.Machines.Base.Expansion;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Expansion
{
    /// <summary>
    /// The Becker port against a real TCP listener on the loopback address: the status bit, the byte order both ways,
    /// and the command-line option.
    /// </summary>
    [TestFixture]
    public class BeckerPortTests
    {
        private const uint Status = BeckerPort.CocoStatusAddress;
        private const uint Data = BeckerPort.CocoStatusAddress + 1;

        // How long a test waits for loopback bytes to arrive before it calls the port broken.
        private const int ArrivalMilliseconds = 2000;

        private TcpListener _listener = null!;
        private int _port;

        [SetUp]
        public void SetUp()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        [TearDown]
        public void TearDown()
        {
            _listener.Dispose();
        }

        [Test]
        public void Port_IsOffUntilConnected()
        {
            using BeckerPort port = new BeckerPort(Status);
            Assert.That(port.IsEnabled, Is.False, "an unconnected port must claim no address");
            Assert.That(port.StartAddress, Is.EqualTo(0xFF41u));
            Assert.That(port.EndAddress, Is.EqualTo(0xFF42u));

            port.Connect("127.0.0.1", _port);
            using Socket server = _listener.AcceptSocket();
            Assert.That(port.IsEnabled, Is.True);
            Assert.That(port.Server, Is.EqualTo("127.0.0.1:" + _port));

            port.Disconnect();
            Assert.That(port.IsEnabled, Is.False);
        }

        [Test]
        public void StatusBitOne_IsSetExactlyWhileAServerByteIsWaiting()
        {
            using BeckerPort port = new BeckerPort(Status);
            port.Connect("127.0.0.1", _port);
            using Socket server = _listener.AcceptSocket();

            Assert.That(port.ReadByte(Status), Is.EqualTo(0x00), "nothing sent yet");

            server.Send(new byte[] { 0x11, 0x22, 0x33 });
            Assert.That(WaitForByte(port), Is.True, "the status bit never came on");
            Assert.That(port.ReadByte(Status), Is.EqualTo(0x02), "only bit 1 is used");

            Assert.That(port.ReadByte(Data), Is.EqualTo(0x11));
            Assert.That(port.ReadByte(Data), Is.EqualTo(0x22));
            Assert.That(port.ReadByte(Status), Is.EqualTo(0x02), "one byte is still waiting");
            Assert.That(port.ReadByte(Data), Is.EqualTo(0x33));
            Assert.That(port.ReadByte(Status), Is.EqualTo(0x00), "all three were read");
            Assert.That(port.ReadByte(Data), Is.EqualTo(0x00), "a read with nothing waiting returns 0");
            Assert.That(port.BytesReceived, Is.EqualTo(3));
        }

        [Test]
        public void DataWrites_ReachTheServerInOrder_AndStatusWritesSendNothing()
        {
            using BeckerPort port = new BeckerPort(Status);
            port.Connect("127.0.0.1", _port);
            using Socket server = _listener.AcceptSocket();

            port.WriteByte(Status, 0x99);
            byte[] request = { 0xD2, 0x00, 0x00, 0x00, 0x10 };
            for (int i = 0; i < request.Length; i++)
            {
                port.WriteByte(Data, request[i]);
            }

            byte[] got = ReceiveExactly(server, request.Length);
            Assert.That(got, Is.EqualTo(request));
            Assert.That(port.BytesSent, Is.EqualTo(request.Length));

            server.ReceiveTimeout = 200;
            byte[] extra = new byte[1];
            Assert.Throws<SocketException>(() => server.Receive(extra), "the status write must not have sent a byte");
        }

        [Test]
        public void Peek_ShowsTheNextByteWithoutTakingIt()
        {
            using BeckerPort port = new BeckerPort(Status);
            port.Connect("127.0.0.1", _port);
            using Socket server = _listener.AcceptSocket();

            server.Send(new byte[] { 0xA5, 0x5A });
            Assert.That(WaitForByte(port), Is.True);

            Assert.That(port.PeekByte(Data), Is.EqualTo(0xA5));
            Assert.That(port.PeekByte(Data), Is.EqualTo(0xA5));
            Assert.That(port.PeekByte(Status), Is.EqualTo(0x02));
            Assert.That(port.ReadByte(Data), Is.EqualTo(0xA5));
            Assert.That(port.ReadByte(Data), Is.EqualTo(0x5A));
        }

        [Test]
        public void ServerClosing_LeavesTheStatusClear()
        {
            using BeckerPort port = new BeckerPort(Status);
            port.Connect("127.0.0.1", _port);
            Socket server = _listener.AcceptSocket();
            server.Send(new byte[] { 0x42 });
            Assert.That(WaitForByte(port), Is.True);
            server.Close();

            Assert.That(port.ReadByte(Data), Is.EqualTo(0x42), "the byte sent before the close is still delivered");
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 300)
            {
                Assert.That(port.ReadByte(Status), Is.EqualTo(0x00));
            }

            port.WriteByte(Data, 0x01);
        }

        [TestCase("", "127.0.0.1", 65504)]
        [TestCase("true", "127.0.0.1", 65504)]
        [TestCase("6800", "127.0.0.1", 6800)]
        [TestCase("dwserver:65505", "dwserver", 65505)]
        public void TryParseServer_AcceptsTheThreeForms(string value, string host, int portNumber)
        {
            Assert.That(BeckerPort.TryParseServer(value, out string h, out int p), Is.True);
            Assert.That(h, Is.EqualTo(host));
            Assert.That(p, Is.EqualTo(portNumber));
        }

        [TestCase("x")]
        [TestCase(":65504")]
        [TestCase("host:0")]
        [TestCase("host:70000")]
        public void TryParseServer_RejectsOtherValues(string value)
        {
            Assert.That(BeckerPort.TryParseServer(value, out _, out _), Is.False);
        }

        [Test]
        public void ApplyOption_ConnectsAndDisconnects()
        {
            using BeckerPort port = new BeckerPort(Status);
            Assert.That(port.ApplyOption(new[] { "--other=1" }), Is.False);
            Assert.That(port.IsEnabled, Is.False);

            Assert.That(port.ApplyOption(new[] { "--becker=127.0.0.1:" + _port }), Is.True);
            using Socket server = _listener.AcceptSocket();
            Assert.That(port.IsConnected, Is.True);

            port.ApplyOption(new[] { "--becker=off" });
            Assert.That(port.IsConnected, Is.False);
            Assert.That(port.IsEnabled, Is.False);
        }

        [Test]
        public void ApplyOption_WithNoServerListening_SaysSo()
        {
            int closedPort = _port;
            _listener.Stop();

            using BeckerPort port = new BeckerPort(Status);
            ArgumentException ex = Assert.Throws<ArgumentException>(() => port.ApplyOption(new[] { "--becker=" + closedPort }))!;
            Assert.That(ex.Message, Does.Contain("no DriveWire server at 127.0.0.1:" + closedPort));
            Assert.That(port.IsEnabled, Is.False);
        }

        private static bool WaitForByte(BeckerPort port)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ArrivalMilliseconds)
            {
                if ((port.ReadByte(Status) & 0x02) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static byte[] ReceiveExactly(Socket socket, int count)
        {
            socket.ReceiveTimeout = ArrivalMilliseconds;
            byte[] buffer = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = socket.Receive(buffer, got, count - got, SocketFlags.None);
                if (n <= 0)
                {
                    break;
                }

                got += n;
            }

            Assert.That(got, Is.EqualTo(count), "the server did not get every byte");
            return buffer;
        }
    }
}
