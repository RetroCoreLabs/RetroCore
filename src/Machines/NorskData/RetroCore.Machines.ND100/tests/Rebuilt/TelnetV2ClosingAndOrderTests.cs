//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net;
using System.Net.Sockets;
using System.Threading;
using NUnit.Framework;
using RetroCore.Buses.NDBus.Telnet;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// TelnetServerV2 closes the connection of a client it is done with, and TelnetModemV2 sends in
    /// the order it was given the bytes, also when its queue is full.
    /// </summary>
    [TestFixture]
    [Category("Telnet")]
    [NonParallelizable]
    public sealed class TelnetV2ClosingAndOrderTests
    {
        private const int LongestWait = 10_000;

        private int _port;

        [SetUp]
        public void SetUp()
        {
            TcpListener any = new TcpListener(IPAddress.Loopback, 0);
            any.Start();
            _port = ((IPEndPoint)any.LocalEndpoint).Port;
            any.Stop();
        }

        [Test]
        public void StopListening_ClosesTheClient()
        {
            using TelnetServerV2 server = StartedServer();
            using Socket caller = Call(server);

            server.StopListening();

            Assert.That(ConnectionIsClosed(caller), Is.True);
        }

        [Test]
        public void ANewCaller_TakesOver_AndTheFirstOneIsClosed()
        {
            using TelnetServerV2 server = StartedServer();
            using Socket first = Call(server);

            using Socket second = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            second.Connect(IPAddress.Loopback, _port);

            Assert.That(ConnectionIsClosed(first), Is.True);
        }

        [Test]
        public void ACallerThatSaysItIsDone_IsClosed()
        {
            using TelnetServerV2 server = StartedServer();
            using Socket caller = Call(server);

            caller.Shutdown(SocketShutdown.Send);

            Assert.That(ConnectionIsClosed(caller), Is.True);
        }

        [Test]
        public void TheModem_KeepsTheOrder_WhenItsQueueIsFull()
        {
            const int Count = 60_000;
            using TelnetModemV2 modem = new TelnetModemV2(true, "127.0.0.1", _port);
            Assert.That(modem.StartModem(), Is.True);
            using Socket caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            caller.ReceiveTimeout = LongestWait;
            caller.Connect(IPAddress.Loopback, _port);
            Assert.That(SpinWait.SpinUntil(() => modem.IsConnected, LongestWait), Is.True);

            Thread sender = new Thread(() =>
            {
                for (int i = 0; i < Count; i++)
                {
                    modem.SendBytes(new byte[] { (byte)(i >> 8), (byte)i });
                }
            });
            sender.Start();
            byte[] received = new byte[Count * 2];
            int length = 0;
            while (length < received.Length)
            {
                int got = caller.Receive(received, length, received.Length - length, SocketFlags.None);
                Assert.That(got, Is.GreaterThan(0), "the connection was closed after " + length + " bytes");
                length += got;
            }
            Assert.That(sender.Join(LongestWait), Is.True);

            for (int i = 0; i < Count; i++)
            {
                int value = (received[i * 2] << 8) | received[i * 2 + 1];
                if (value != i) Assert.Fail("number " + i + " arrived as " + value);
            }
        }

        private TelnetServerV2 StartedServer()
        {
            TelnetServerV2 server = new TelnetServerV2();
            Assert.That(server.StartServer("127.0.0.1", _port), Is.True);
            return server;
        }

        private Socket Call(TelnetServerV2 server)
        {
            Socket caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            caller.Connect(IPAddress.Loopback, _port);
            Assert.That(SpinWait.SpinUntil(() => server.HasClient, LongestWait), Is.True);
            return caller;
        }

        // The caller sees the other side close: a read ends with no bytes, or with a reset.
        private static bool ConnectionIsClosed(Socket caller)
        {
            caller.ReceiveTimeout = LongestWait;
            try
            {
                return caller.Receive(new byte[16]) == 0;
            }
            catch (SocketException ex)
            {
                return ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted;
            }
        }
    }
}
