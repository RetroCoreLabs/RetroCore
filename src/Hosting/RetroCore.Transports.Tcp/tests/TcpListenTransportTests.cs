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
    /// Loopback tests for <see cref="TcpListenTransport"/>. Each test
    /// allocates a free port via OS-level binding to avoid conflicting
    /// with other tests / running daemons.
    /// </summary>
    [TestFixture]
    public sealed class TcpListenTransportTests
    {
        private static int AllocateFreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static bool WaitForState(TcpListenTransport t, ConsoleTransportState s, int timeoutMs = 2000)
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

        [Test]
        public void Attach_Transitions_Idle_To_Opening()
        {
            int port = AllocateFreePort();
            TcpListenTransport transport = new TcpListenTransport(port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                Assert.That(transport.State, Is.EqualTo(ConsoleTransportState.Idle));
                transport.Attach(console);
                Assert.That(WaitForState(transport, ConsoleTransportState.Opening), Is.True,
                    "Transport must reach Opening after Attach binds the listener.");
            }
            finally
            {
                transport.Detach();
            }
        }

        /// <summary>
        /// A machine whose input is full refuses a byte now and then; every byte the client sent still
        /// arrives, in order. The refused bytes used to be dropped without a word.
        /// </summary>
        [Test]
        public void BytesRefusedByAFullMachine_AreDeliveredLater()
        {
            int port = AllocateFreePort();
            TcpListenTransport transport = new TcpListenTransport(port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole();
            console.RefuseEveryNthTry = 3;
            transport.Attach(console);
            try
            {
                Assert.That(WaitForState(transport, ConsoleTransportState.Opening), Is.True);

                using TcpClient client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                Assert.That(WaitForState(transport, ConsoleTransportState.Open), Is.True);

                byte[] sent = new byte[200];
                for (int i = 0; i < sent.Length; i++)
                {
                    sent[i] = (byte)i;
                }
                NetworkStream stream = client.GetStream();
                stream.Write(sent, 0, sent.Length);
                stream.Flush();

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
            }
        }

        [Test]
        public void RoundTrip_BytesFlowBothDirections()
        {
            int port = AllocateFreePort();
            TcpListenTransport transport = new TcpListenTransport(port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole();
            transport.Attach(console);
            try
            {
                Assert.That(WaitForState(transport, ConsoleTransportState.Opening), Is.True);

                using TcpClient client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                Assert.That(WaitForState(transport, ConsoleTransportState.Open), Is.True,
                    "Transport must reach Open after a client connects.");

                NetworkStream stream = client.GetStream();

                // Machine → host: emit two bytes and verify socket receives them.
                console.EmitFromMachine((byte)'A');
                console.EmitFromMachine((byte)'B');
                byte[] recv = new byte[2];
                int total = 0;
                int deadline = Environment.TickCount + 2000;
                while (total < 2 && Environment.TickCount < deadline)
                {
                    if (client.Available > 0)
                    {
                        total += stream.Read(recv, total, recv.Length - total);
                    }
                    else
                    {
                        Thread.Sleep(10);
                    }
                }
                Assert.That(total, Is.EqualTo(2), "Machine-emitted bytes must arrive at the TCP client.");
                Assert.That(recv[0], Is.EqualTo((byte)'A'));
                Assert.That(recv[1], Is.EqualTo((byte)'B'));

                // Host → machine: client writes, port.TryWriteByte captures.
                stream.WriteByte((byte)'X');
                stream.WriteByte((byte)'Y');
                stream.Flush();
                int waited = 0;
                while (console.HostWriteLog.Count < 2 && waited < 2000)
                {
                    Thread.Sleep(20);
                    waited += 20;
                }
                Assert.That(console.HostWriteLog.Count, Is.EqualTo(2), "Client-sent bytes must arrive at the port.");
                Assert.That(console.HostWriteLog[0], Is.EqualTo((byte)'X'));
                Assert.That(console.HostWriteLog[1], Is.EqualTo((byte)'Y'));
            }
            finally
            {
                transport.Detach();
            }
        }

        /// <summary>
        /// On a 7E1 line the telnet client is the terminal: the parity bit the machine sends is dropped
        /// before the client sees the byte, and each byte the client types reaches the machine with
        /// even parity in bit 7 (SunOS's 'italy login:' and the reply to it).
        /// </summary>
        [Test]
        public void SevenEvenLine_ClientSeesPlainText_AndTypesWithParity()
        {
            int port = AllocateFreePort();
            TcpListenTransport transport = new TcpListenTransport(port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole { LineFormat = ConsoleLineFormat.SevenEven };
            transport.Attach(console);
            try
            {
                Assert.That(WaitForState(transport, ConsoleTransportState.Opening), Is.True);
                using TcpClient client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                Assert.That(WaitForState(transport, ConsoleTransportState.Open), Is.True);
                NetworkStream stream = client.GetStream();

                // 'a' as SunOS sends it: 0xE1 (0x61 plus the even-parity bit).
                console.EmitFromMachine(0xE1);
                int got = -1;
                int deadline = Environment.TickCount + 2000;
                while (got < 0 && Environment.TickCount < deadline)
                {
                    if (client.Available > 0) got = stream.ReadByte();
                    else Thread.Sleep(10);
                }
                Assert.That(got, Is.EqualTo('a'), "the client sees the letter without the parity bit");

                stream.WriteByte((byte)'n');
                stream.Flush();
                int waited = 0;
                while (console.HostWriteLog.Count < 1 && waited < 2000)
                {
                    Thread.Sleep(20);
                    waited += 20;
                }
                Assert.That(console.HostWriteLog.Count, Is.EqualTo(1));
                Assert.That(console.HostWriteLog[0], Is.EqualTo(0xEE), "'n' (0x6E, five 1-bits) gets the parity bit");
            }
            finally
            {
                transport.Detach();
            }
        }

        [Test]
        public void ClientDisconnect_TransportReturnsToOpening()
        {
            int port = AllocateFreePort();
            TcpListenTransport transport = new TcpListenTransport(port, stripTelnetIac: false);
            FakeMachineConsole console = new FakeMachineConsole();
            transport.Attach(console);
            try
            {
                Assert.That(WaitForState(transport, ConsoleTransportState.Opening), Is.True);

                TcpClient client = new TcpClient();
                client.Connect(IPAddress.Loopback, port);
                Assert.That(WaitForState(transport, ConsoleTransportState.Open), Is.True);

                client.Close();
                Assert.That(WaitForState(transport, ConsoleTransportState.Opening, 3000), Is.True,
                    "After the client disconnects the transport must return to Opening to accept the next one.");
            }
            finally
            {
                transport.Detach();
            }
        }

        [Test]
        public void Detach_TransitionsToClosed()
        {
            int port = AllocateFreePort();
            TcpListenTransport transport = new TcpListenTransport(port);
            FakeMachineConsole console = new FakeMachineConsole();
            transport.Attach(console);
            WaitForState(transport, ConsoleTransportState.Opening);
            transport.Detach();
            Assert.That(transport.State, Is.EqualTo(ConsoleTransportState.Closed));
        }

        [Test]
        public void InvalidPort_ThrowsAtConstruction()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TcpListenTransport(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TcpListenTransport(70000));
        }
    }
}
