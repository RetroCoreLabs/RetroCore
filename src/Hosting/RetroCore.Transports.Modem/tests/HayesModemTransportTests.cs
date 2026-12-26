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
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Transports.Modem.Tests
{
    /// <summary>
    /// End-to-end tests for <see cref="HayesModemTransport"/>. Drives the
    /// modem through a <see cref="FakeMachineConsole"/> and observes the
    /// response stream that the modem queues toward the machine.
    /// </summary>
    [TestFixture]
    public sealed class HayesModemTransportTests
    {
        private const int DrainSettleMs = 250;
        private const int CarrierWaitMs = 3000;

        private static int AllocateFreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static bool WaitUntil(Func<bool> predicate, int timeoutMs)
        {
            int waited = 0;
            while (waited < timeoutMs)
            {
                if (predicate()) return true;
                Thread.Sleep(20);
                waited += 20;
            }
            return predicate();
        }

        [Test]
        public void BareAt_RespondsOk()
        {
            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                modem.Attach(console);
                console.TypeCommand("AT");

                Assert.That(WaitUntil(() => console.Snapshot().Contains("OK"), 1000),
                    Is.True, $"Expected OK in response; got '{console.Snapshot()}'");
            }
            finally
            {
                modem.Detach();
            }
        }

        [Test]
        public void EchoEnabled_MirrorsCommandBytesBackToMachine()
        {
            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                modem.Attach(console);
                console.TypeCommand("AT");

                // Echo + OK both surface. Echo characters are pulled from the
                // RX queue by the drain timer, so allow the timer to tick.
                Assert.That(WaitUntil(() => console.Snapshot().Contains("AT") && console.Snapshot().Contains("OK"), 1000),
                    Is.True, $"Expected echoed 'AT' and 'OK'; got '{console.Snapshot()}'");
            }
            finally
            {
                modem.Detach();
            }
        }

        [Test]
        public void EchoOff_SuppressesEchoButStillReturnsOk()
        {
            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                modem.Attach(console);
                console.TypeCommand("ATE0");
                Assert.That(WaitUntil(() => console.Snapshot().Contains("OK"), 1000), Is.True);
                console.Clear();

                console.TypeCommand("AT");
                Assert.That(WaitUntil(() => console.Snapshot().Contains("OK"), 1000), Is.True);

                string snap = console.Snapshot();
                Assert.That(snap.Contains("OK"), Is.True);
                Assert.That(snap.Contains("AT"), Is.False, $"Echo should be off — snap='{snap}'");
            }
            finally
            {
                modem.Detach();
            }
        }

        [Test]
        public void Hangup_FromCommandMode_RespondsOk()
        {
            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                modem.Attach(console);
                console.TypeCommand("ATH");
                Assert.That(WaitUntil(() => console.Snapshot().Contains("OK"), 1000), Is.True);
                Assert.That(modem.ModemState, Is.EqualTo(ModemState.CommandMode));
            }
            finally
            {
                modem.Detach();
            }
        }

        [Test]
        public void IpQuery_EmitsLoopbackAddress()
        {
            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                modem.Attach(console);
                console.TypeCommand("AT+IP?");
                Assert.That(WaitUntil(() => console.Snapshot().Contains("127.0.0.1"), 1000),
                    Is.True, $"Expected loopback IP; got '{console.Snapshot()}'");
                Assert.That(WaitUntil(() => console.Snapshot().Contains("OK"), 1000), Is.True);
            }
            finally
            {
                modem.Detach();
            }
        }

        [Test]
        public void DialClosedPort_ReportsNoCarrier()
        {
            int closedPort = AllocateFreePort();   // free port — nothing listening
            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            try
            {
                modem.Attach(console);
                console.TypeCommand("ATDT127.0.0.1:" + closedPort);

                Assert.That(WaitUntil(() => console.Snapshot().Contains("NO CARRIER"), CarrierWaitMs),
                    Is.True, $"Expected NO CARRIER; got '{console.Snapshot()}'");
                Assert.That(modem.ModemState, Is.EqualTo(ModemState.CommandMode));
            }
            finally
            {
                modem.Detach();
            }
        }

        [Test]
        public void DialOpenPort_EmitsConnectAndForwardsBytesBothWays()
        {
            int port = AllocateFreePort();
            TcpListener server = new TcpListener(IPAddress.Loopback, port);
            server.Start();

            HayesModemTransport modem = new HayesModemTransport(new NullTransport());
            FakeMachineConsole console = new FakeMachineConsole();
            TcpClient? serverSide = null;
            try
            {
                modem.Attach(console);
                console.TypeCommand("ATDT127.0.0.1:" + port);

                serverSide = server.AcceptTcpClient();
                Assert.That(WaitUntil(() => console.Snapshot().Contains("CONNECT"), CarrierWaitMs),
                    Is.True, $"Expected CONNECT; got '{console.Snapshot()}'");
                Assert.That(WaitUntil(() => modem.ModemState == ModemState.DataMode, CarrierWaitMs),
                    Is.True, "Expected modem to transition to DataMode after CONNECT");

                // Machine → remote: send 'X' from machine; expect the server
                // socket to receive it.
                NetworkStream peerStream = serverSide.GetStream();
                console.EmitFromMachine((byte)'X');
                byte[] inbound = new byte[1];
                peerStream.ReadTimeout = 2000;
                int read = peerStream.Read(inbound, 0, 1);
                Assert.That(read, Is.EqualTo(1));
                Assert.That(inbound[0], Is.EqualTo((byte)'X'));

                // Remote → machine: server writes a byte; the modem must
                // queue it back at the fake console.
                console.Clear();
                peerStream.WriteByte((byte)'Y');
                peerStream.Flush();
                Assert.That(WaitUntil(() => console.Snapshot().Contains("Y"), 2000),
                    Is.True, $"Expected 'Y' from remote at console; got '{console.Snapshot()}'");
            }
            finally
            {
                try { serverSide?.Close(); } catch { }
                try { server.Stop(); } catch { }
                modem.Detach();
            }
        }

        /// <summary>
        /// A number in the phone book (the shared <see cref="ModemPhoneBook"/>) is called at the
        /// host and port the book gives.
        /// </summary>
        [Test]
        public void DialListedNumber_CallsThePhoneBooksHostAndPort()
        {
            TcpListener server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            int port = ((IPEndPoint)server.LocalEndpoint).Port;
            Assert.That(ModemPhoneBook.TryParse("5551234=127.0.0.1:" + port, out ModemPhoneBook book, out string error), Is.True, error);

            HayesModemTransport modem = new HayesModemTransport(new NullTransport(), book);
            FakeMachineConsole console = new FakeMachineConsole();
            TcpClient? serverSide = null;
            try
            {
                modem.Attach(console);
                console.TypeCommand("ATDT5551234");

                Assert.That(WaitUntil(() => server.Pending(), CarrierWaitMs), Is.True, "the call did not reach the phone book's listener");
                serverSide = server.AcceptTcpClient();
                Assert.That(WaitUntil(() => console.Snapshot().Contains("CONNECT"), CarrierWaitMs),
                    Is.True, $"Expected CONNECT; got '{console.Snapshot()}'");
            }
            finally
            {
                try { serverSide?.Close(); } catch { }
                try { server.Stop(); } catch { }
                modem.Detach();
            }
        }
    }
}
