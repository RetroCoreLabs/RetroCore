//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Integration tests for the <see cref="TelnetPortSelectorServer"/> over a loopback socket:
    /// the menu shows only FREE ports, selecting one binds + marks it busy, bytes flow both ways,
    /// and disconnecting frees the port.
    /// </summary>
    [TestFixture]
    public class TelnetPortSelectorServerTests
    {
        [Test]
        public void Select_Binds_MarksBusy_AndClientBytesReachDevice()
        {
            FakeCharacterDeviceRegistry reg = new FakeCharacterDeviceRegistry();
            FakeMachineConsole dev0 = new FakeMachineConsole("serial0");
            reg.Add(dev0);
            reg.Add(new FakeMachineConsole("serial1"));

            TelnetPortSelectorServer server = new TelnetPortSelectorServer(reg, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                using TcpClient client = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s = client.GetStream();
                DrainFor(s, 200);                       // greeting + menu

                WriteAscii(s, "1\n");                    // pick the first free port (serial0)
                Assert.That(SpinUntil(() => reg.IsBusy("serial0"), 2000), Is.True, "selecting binds + marks the port busy");
                Assert.That(server.ActiveBindingCount, Is.EqualTo(1));

                WriteAscii(s, "AB");                      // client -> device RX
                Assert.That(SpinUntil(() => dev0.HostWriteLog.Count >= 2, 2000), Is.True, "client bytes must reach the device");
                Assert.That(dev0.HostWriteLog[dev0.HostWriteLog.Count - 2], Is.EqualTo((byte)'A'));
                Assert.That(dev0.HostWriteLog[dev0.HostWriteLog.Count - 1], Is.EqualTo((byte)'B'));
            }
            finally { server.Stop(); }
        }

        [Test]
        public void BusyPort_IsShownAsBusyInTheNextClientMenu()
        {
            FakeCharacterDeviceRegistry reg = new FakeCharacterDeviceRegistry();
            reg.Add(new FakeMachineConsole("serial0"));
            reg.Add(new FakeMachineConsole("serial1"));

            TelnetPortSelectorServer server = new TelnetPortSelectorServer(reg, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                // Client 1 grabs serial0.
                using TcpClient c1 = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s1 = c1.GetStream();
                DrainFor(s1, 200);
                WriteAscii(s1, "1\n");
                Assert.That(SpinUntil(() => reg.IsBusy("serial0"), 2000), Is.True);

                // Client 2's menu shows serial1 free and serial0 busy.
                // Changed 2026-11-18: Ronny decided 2026-11-12 that a busy port is SHOWN as busy
                // (serial-port-shared-server-design.md, Decisions); it used to be hidden.
                using TcpClient c2 = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s2 = c2.GetStream();
                string menu = DrainFor(s2, 400);
                Assert.That(menu, Does.Contain("serial1"), "free port must be offered");
                Assert.That(menu, Does.Contain("serial0"), "busy port is shown");
                Assert.That(menu, Does.Contain("busy - telnet from 127.0.0.1"), "shown as busy, with who holds it");
            }
            finally { server.Stop(); }
        }

        [Test]
        public void ClientDisconnect_FreesThePort()
        {
            FakeCharacterDeviceRegistry reg = new FakeCharacterDeviceRegistry();
            reg.Add(new FakeMachineConsole("serial0"));

            TelnetPortSelectorServer server = new TelnetPortSelectorServer(reg, 0);
            Assert.That(server.Start(), Is.True);
            try
            {
                TcpClient client = new TcpClient("127.0.0.1", server.Port);
                NetworkStream s = client.GetStream();
                DrainFor(s, 200);
                WriteAscii(s, "1\n");
                Assert.That(SpinUntil(() => reg.IsBusy("serial0"), 2000), Is.True);

                client.Close();   // disconnect — the binding must free the port
                Assert.That(SpinUntil(() => !reg.IsBusy("serial0"), 2000), Is.True, "disconnect must free the port");
                Assert.That(server.ActiveBindingCount, Is.EqualTo(0));
            }
            finally { server.Stop(); }
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private static void WriteAscii(NetworkStream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
            s.Flush();
        }

        // Read whatever arrives within the window, decoded as ASCII (telnet IAC bytes decode to noise
        // but the menu text is plain ASCII, so substring checks still work).
        private static string DrainFor(NetworkStream s, int ms)
        {
            s.ReadTimeout = 60;
            StringBuilder sb = new StringBuilder();
            byte[] buf = new byte[512];
            int waited = 0;
            while (waited < ms)
            {
                try
                {
                    int n = s.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    for (int i = 0; i < n; i++) if (buf[i] >= 0x20 && buf[i] < 0x7F) sb.Append((char)buf[i]);
                }
                catch (System.IO.IOException) { Thread.Sleep(30); waited += 30; }
            }
            return sb.ToString();
        }

        private static bool SpinUntil(Func<bool> cond, int timeoutMs)
        {
            int waited = 0;
            while (!cond() && waited < timeoutMs) { Thread.Sleep(10); waited += 10; }
            return cond();
        }
        // ── Listen setting (console.mux.listen, added 2026-12-11) ──

        [Test]
        public void Listen_Local_TakesThisComputer_AndNotAnotherAddressOfIt()
        {
            SharedSerialServerOptions options = new SharedSerialServerOptions { ListenAddress = "local" };
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(new FakeCharacterDeviceRegistry(), 0, options);
            Assert.That(server.Start(), Is.True, "start: " + server.StartProblem);
            try
            {
                Assert.That(TryConnect(System.Net.IPAddress.Loopback, server.Port), Is.True, "127.0.0.1 port " + server.Port + " must answer with listen = local");
                System.Net.IPAddress? card = FirstCardAddress();
                TestContext.Out.WriteLine("other address of this computer: " + (card == null ? "none up, that half not checked" : card.ToString()));
                if (card != null)
                {
                    Assert.That(TryConnect(card, server.Port), Is.False, card + " port " + server.Port + " must not answer with listen = local");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        public void Listen_All_IsTheDefault_AndAnswersOnACardAddress()
        {
            SharedSerialServerOptions options = new SharedSerialServerOptions();
            Assert.That(options.ListenAddress, Is.EqualTo("all"));
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(new FakeCharacterDeviceRegistry(), 0, options);
            Assert.That(server.Start(), Is.True, "start: " + server.StartProblem);
            try
            {
                Assert.That(TryConnect(System.Net.IPAddress.Loopback, server.Port), Is.True, "127.0.0.1 port " + server.Port);
                System.Net.IPAddress? card = FirstCardAddress();
                TestContext.Out.WriteLine("card address: " + (card == null ? "none up, that half not checked" : card.ToString()));
                if (card != null)
                {
                    Assert.That(TryConnect(card, server.Port), Is.True, card + " port " + server.Port + " must answer with listen = all");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        public void Listen_NotUnderstood_DoesNotStart_AndSaysWhy()
        {
            SharedSerialServerOptions options = new SharedSerialServerOptions { ListenAddress = "no-such-card-xyz" };
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(new FakeCharacterDeviceRegistry(), 0, options);
            Assert.That(server.Start(), Is.False);
            Assert.That(server.StartProblem, Does.Contain("no-such-card-xyz"), server.StartProblem);
        }

        private static bool TryConnect(System.Net.IPAddress address, int port)
        {
            using TcpClient client = new TcpClient();
            try
            {
                return client.ConnectAsync(address, port).Wait(2000) && client.Connected;
            }
            catch (AggregateException)
            {
                return false;
            }
        }

        // An IPv4 address of a card that is up, other than loopback: null when there is none.
        private static System.Net.IPAddress? FirstCardAddress()
        {
            List<RetroCore.Abstractions.Network.HostNetworkCard> cards = RetroCore.Abstractions.Network.HostListenAddresses.Cards();
            for (int i = 0; i < cards.Count; i++)
            {
                for (int a = 0; a < cards[i].Addresses.Count; a++)
                {
                    if (!System.Net.IPAddress.IsLoopback(cards[i].Addresses[a])) return cards[i].Addresses[a];
                }
            }
            return null;
        }
    }
}
