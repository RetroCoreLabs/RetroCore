//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Buses.NDBus.Telnet;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Telnet
{
    /// <summary>
    /// What a TCP line (TelnetModem) does when its connection comes, goes, or a second client tries to
    /// get on it.
    /// </summary>
    /// <remarks>
    /// Found 2026-12-23 on two running ND-100 machines (D100 listening for D103 on an HDLC port):
    /// an ESP32 gateway connected to D100's port first. D103 connected second; Windows completed
    /// that connection by itself, so D103 saw "connected" and sent SINTRAN link-start frames into a
    /// socket nobody read, for an hour. When the gateway was unplugged D100 took D103's connection
    /// and got all 3525 frames in one burst, which left the link up on one side only. And the
    /// modem's carrier was switched on at start and never off, so nothing told the card that a
    /// line had dropped.
    /// </remarks>
    [TestFixture]
    [Category("Telnet")]
    [NonParallelizable]
    public class TelnetModemLineDropTests
    {
        [Test]
        public void Carrier_IsOffWithNobodyConnected_OnWhileConnected_OffAgainWhenTheClientLeaves()
        {
            int port = FreePort();
            TelnetModem modem = new TelnetModem();
            List<bool> carrierEvents = new List<bool>();
            modem.OnSignalDetector += on =>
            {
                lock (carrierEvents)
                {
                    carrierEvents.Add(on);
                }
            };

            try
            {
                Assert.That(modem.StartModem(true, "127.0.0.1", port), Is.True);
                Thread.Sleep(200);
                Assert.That(modem.DataSetReady, Is.True, "the modem itself is ready as soon as it is started");
                Assert.That(modem.SignalDetector, Is.False, "no connection: no carrier");

                TcpClient client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                WaitUntil(() => modem.IsConnected, 5000, "the modem did not see the client");
                Assert.That(modem.SignalDetector, Is.True, "connected: carrier on");

                client.Close();
                WaitUntil(() => !modem.IsConnected, 5000, "the modem did not see the client leave");
                Assert.That(modem.SignalDetector, Is.False, "the connection is gone: carrier off");
                Assert.That(modem.DataSetReady, Is.True, "the modem itself is still ready");

                lock (carrierEvents)
                {
                    Assert.That(carrierEvents, Is.EqualTo(new[] { true, false }), "one carrier-on and one carrier-off event");
                }
            }
            finally
            {
                modem.Stop();
            }
        }

        [Test]
        public void Carrier_OnTheConnectingSide_FollowsTheConnectionToo()
        {
            int port = FreePort();
            TcpListener far = new TcpListener(IPAddress.Loopback, port);
            far.Start();
            TelnetModem modem = new TelnetModem();

            try
            {
                Assert.That(modem.StartModem(false, "127.0.0.1", port), Is.True);
                using (TcpClient accepted = far.AcceptTcpClient())
                {
                    WaitUntil(() => modem.IsConnected, 5000, "the modem did not connect");
                    Assert.That(modem.SignalDetector, Is.True, "connected: carrier on");

                    // The far end goes away for good: stop listening first, so the modem cannot
                    // connect again, then close the connection.
                    far.Stop();
                }

                WaitUntil(() => !modem.SignalDetector, 5000, "the carrier stayed on after the far end closed");
                Assert.That(modem.IsConnected, Is.False);
            }
            finally
            {
                far.Stop();
                modem.Stop();
            }
        }

        [Test]
        public void SecondClient_IsRefusedWhileTheFirstIsServed_AndTheNextOneGetsInAfterItLeaves()
        {
            int port = FreePort();
            TelnetModem modem = new TelnetModem();
            List<byte> received = new List<byte>();
            modem.OnReceivedData += (data, length) =>
            {
                lock (received)
                {
                    for (int i = 0; i < length; i++)
                    {
                        received.Add(data[i]);
                    }
                }
            };

            try
            {
                Assert.That(modem.StartModem(true, "127.0.0.1", port), Is.True);

                TcpClient first = new TcpClient();
                first.Connect(IPAddress.Loopback, port);
                WaitUntil(() => modem.IsConnected, 5000, "the modem did not see the first client");

                // The second client must not get a connection at all: before the fix the operating
                // system completed it (listen backlog) and the client believed it was on the line.
                using (TcpClient second = new TcpClient())
                {
                    SocketException? refused = Assert.Throws<SocketException>(
                        () => second.Connect(IPAddress.Loopback, port),
                        "a second client got a connection while the first one was served");
                    Assert.That(refused!.SocketErrorCode, Is.EqualTo(SocketError.ConnectionRefused));
                }

                // The first client is still the one on the line.
                first.GetStream().Write(new byte[] { 0x11 }, 0, 1);
                WaitUntil(() => Count(received) == 1, 5000, "the first client's byte did not arrive");

                first.Close();
                WaitUntil(() => !modem.IsConnected, 5000, "the modem did not see the first client leave");

                // The line is free: the next client gets in, and only what it sends arrives.
                using (TcpClient third = ConnectWithRetry(port, 5000))
                {
                    WaitUntil(() => modem.IsConnected, 5000, "the modem did not see the third client");
                    third.GetStream().Write(new byte[] { 0x33 }, 0, 1);
                    WaitUntil(() => Count(received) == 2, 5000, "the third client's byte did not arrive");
                }

                lock (received)
                {
                    Assert.That(received.ToArray(), Is.EqualTo(new byte[] { 0x11, 0x33 }));
                }
            }
            finally
            {
                modem.Stop();
            }
        }

        [Test]
        public void KeepAlive_IsSwitchedOnWithTheStatedTimes()
        {
            using Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            Assert.That(TcpKeepAlive.Enable(socket), Is.True, "the operating system refused a keep-alive setting");

            Assert.That((int)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive)!, Is.Not.EqualTo(0));
            Assert.That((int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime)!, Is.EqualTo(TcpKeepAlive.IdleSeconds));
            Assert.That((int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval)!, Is.EqualTo(TcpKeepAlive.IntervalSeconds));
            Assert.That((int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount)!, Is.EqualTo(TcpKeepAlive.ProbeCount));
        }

        private static int Count(List<byte> list)
        {
            lock (list)
            {
                return list.Count;
            }
        }

        /// <summary>The port opens again a moment after the client before left; try until it does.</summary>
        private static TcpClient ConnectWithRetry(int port, int timeoutMs)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            SocketException? last = null;
            while (DateTime.UtcNow < end)
            {
                TcpClient client = new TcpClient();
                try
                {
                    client.Connect(IPAddress.Loopback, port);
                    return client;
                }
                catch (SocketException ex)
                {
                    last = ex;
                    client.Dispose();
                    Thread.Sleep(50);
                }
            }

            Assert.Fail($"could not connect to port {port} within {timeoutMs} ms: {last?.Message}");
            throw last!;
        }

        private static int FreePort()
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static void WaitUntil(Func<bool> condition, int timeoutMs, string what)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition() && DateTime.UtcNow < end)
            {
                Thread.Sleep(20);
            }

            Assert.That(condition(), Is.True, what);
        }
    }
}
