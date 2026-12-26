//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Tests for <see cref="TcpConnectTransport"/>. Uses a real
    /// loopback <see cref="TcpListener"/> as the remote peer; backoff
    /// timing is not driven by a fake clock, but the test only asserts
    /// state transitions, not exact delays.
    /// </summary>
    [TestFixture]
    public sealed class TcpConnectTransportTests
    {
        private static int AllocateFreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static bool WaitForState(TcpConnectTransport t, ConsoleTransportState s, int timeoutMs = 3000)
        {
            int slept = 0;
            while (slept < timeoutMs)
            {
                if (t.State == s) return true;
                Thread.Sleep(20);
                slept += 20;
            }
            return t.State == s;
        }

        /// <summary>
        /// A machine whose input is full refuses a byte now and then; every byte the remote sent still
        /// arrives, in order. The refused bytes used to be dropped without a word (found on a live
        /// TDV 2200 run against SINTRAN, 2026-12-09).
        /// </summary>
        [Test]
        public void Connect_BytesRefusedByAFullMachine_AreDeliveredLater()
        {
            int port = AllocateFreePort();
            TcpListener listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();

            TcpConnectTransport transport = new TcpConnectTransport(IPAddress.Loopback.ToString(), port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole();
            console.RefuseEveryNthTry = 3;

            try
            {
                transport.Attach(console);

                TcpClient acceptedRaw = listener.AcceptTcpClient();
                NetworkStream remote = acceptedRaw.GetStream();
                Assert.That(WaitForState(transport, ConsoleTransportState.Open), Is.True);

                byte[] sent = new byte[200];
                for (int i = 0; i < sent.Length; i++)
                {
                    sent[i] = (byte)i;
                }
                remote.Write(sent, 0, sent.Length);
                remote.Flush();

                int deadline = Environment.TickCount + 5000;
                while (console.HostWriteLog.Count < sent.Length && Environment.TickCount < deadline)
                {
                    Thread.Sleep(20);
                }

                Assert.That(console.RefusedTries, Is.GreaterThan(0), "the fake never refused a byte, so the test proves nothing");
                Assert.That(console.HostWriteLog.Count, Is.EqualTo(sent.Length));
                for (int i = 0; i < sent.Length; i++)
                {
                    Assert.That(console.HostWriteLog[i], Is.EqualTo(sent[i]), "byte " + i);
                }
            }
            finally
            {
                transport.Detach();
                listener.Stop();
            }
        }

        [Test]
        public void Connect_BytesFlowBothDirections()
        {
            int port = AllocateFreePort();
            TcpListener listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();

            TcpConnectTransport transport = new TcpConnectTransport(IPAddress.Loopback.ToString(), port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole();

            try
            {
                transport.Attach(console);

                TcpClient acceptedRaw = listener.AcceptTcpClient();
                NetworkStream remote = acceptedRaw.GetStream();
                Assert.That(WaitForState(transport, ConsoleTransportState.Open), Is.True);

                // Remote → machine.
                remote.WriteByte((byte)'P');
                remote.WriteByte((byte)'Q');
                remote.Flush();
                int waited = 0;
                while (console.HostWriteLog.Count < 2 && waited < 2000)
                {
                    Thread.Sleep(20);
                    waited += 20;
                }
                Assert.That(console.HostWriteLog.Count, Is.EqualTo(2));
                Assert.That(console.HostWriteLog[0], Is.EqualTo((byte)'P'));
                Assert.That(console.HostWriteLog[1], Is.EqualTo((byte)'Q'));

                // Machine → remote.
                console.EmitFromMachine((byte)'M');
                console.EmitFromMachine((byte)'N');
                byte[] buf = new byte[2];
                int total = 0;
                int deadline = Environment.TickCount + 2000;
                while (total < 2 && Environment.TickCount < deadline)
                {
                    if (acceptedRaw.Available > 0)
                    {
                        total += remote.Read(buf, total, buf.Length - total);
                    }
                    else
                    {
                        Thread.Sleep(10);
                    }
                }
                Assert.That(total, Is.EqualTo(2));
                Assert.That(buf[0], Is.EqualTo((byte)'M'));
                Assert.That(buf[1], Is.EqualTo((byte)'N'));

                acceptedRaw.Close();
            }
            finally
            {
                transport.Detach();
                listener.Stop();
            }
        }

        [Test]
        public void ConnectToClosedPort_TransitionsToFailedAndDetachInterruptsBackoff()
        {
            int port = AllocateFreePort();
            // Nothing is listening on `port` — connect will refuse.
            TcpConnectTransport transport = new TcpConnectTransport(IPAddress.Loopback.ToString(), port);
            FakeMachineConsole console = new FakeMachineConsole();

            transport.Attach(console);
            Assert.That(WaitForState(transport, ConsoleTransportState.Failed, 3000), Is.True,
                "Connect to closed port must transition to Failed.");

            // Detach should interrupt the 1s backoff and reach Closed quickly.
            int t0 = Environment.TickCount;
            transport.Detach();
            int elapsed = Environment.TickCount - t0;
            Assert.That(transport.State, Is.EqualTo(ConsoleTransportState.Closed));
            Assert.That(elapsed, Is.LessThan(1500),
                "Detach must interrupt the backoff sleep rather than wait it out.");
        }

        [Test]
        public void InvalidArgs_ThrowAtConstruction()
        {
            Assert.Throws<ArgumentException>(() => _ = new TcpConnectTransport("  ", 1234));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TcpConnectTransport("host", 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TcpConnectTransport("host", 70000));
        }
    }
}
