//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: LanceHostLinkTests.cs
// PURPOSE: The legacy LANCE (ND-100 Ethernet II card, legacy Sun-3) on the one host network
//          path every machine uses: RetroIO's backends + EthernetManager, through
//          RetroCore.Buses.NDBus.Network.LanceHostLink.
//
//   A bare Am7990Lance with its rings in a byte array (little-endian DMA, no byte swap)
//   is initialised through its registers like a driver would, so frames go through the
//   real chip both ways: the LANCE's own transmit reaches the backend, and a frame from
//   the backend lands in the LANCE's receive ring. No machine, no firmware, no host network
//   except the loopback TCP link test.
//
//   What is checked:
//   - a received frame waits in the backend until the link polls, and is handed to the
//     LANCE on the polling thread (the emulation thread), never on the thread it came from;
//   - Clock() polls every PollIntervalClocks clocks, not sooner;
//   - a frame the LANCE transmits reaches the backend byte for byte;
//   - a short frame lands in the ring padded to 60 bytes, once (no double padding);
//   - every old --net= spelling still makes the backend it made before, and nat is new;
//   - two LANCEs on a real TCP link (listen + tcp) exchange frames both ways.
// ============================================================================

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.Chips.Amd;
using RetroCore.Buses.NDBus.Network;
using NUnit.Framework;
using RetroIO.Network.Ethernet;
using RetroIO.Network.Nat;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [NonParallelizable] // the backend registry is one per process
    public class LanceHostLinkTests
    {
        private const uint BaseAddr = 0xEF00A0;
        private const uint InitBlock = 0x1000;
        private const uint RxRing = 0x2000;
        private const uint TxRing = 0x3000;
        private const uint RxBufBase = 0x4000;
        private const uint TxBuf = 0x10000;
        private const int RxBufSize = 1600;
        private const int RxRingLen = 3;   // 2^3 = 8 descriptors
        private const int TxRingLen = 0;   // 1 descriptor

        private static readonly byte[] CardMac = { 0x08, 0x00, 0x26, 0xD2, 0x00, 0x00 };

        /// <summary>One LANCE with its DMA memory.</summary>
        private sealed class Station
        {
            public readonly byte[] Ram = new byte[128 * 1024];
            public readonly Am7990Lance Lance;
            public readonly LanceHostLink Link;

            public Station(string name, byte[] mac)
            {
                Lance = new Am7990Lance(BaseAddr, 4, name);
                Lance.DmaIn = addr =>
                {
                    uint a = addr & 0x1FFFF;
                    return (ushort)(Ram[a] | (Ram[a + 1] << 8));
                };
                Lance.DmaOut = (addr, val) =>
                {
                    uint a = addr & 0x1FFFF;
                    Ram[a] = (byte)(val & 0xFF);
                    Ram[a + 1] = (byte)(val >> 8);
                };
                Link = new LanceHostLink(name, Lance);
                Init(mac);
            }

            public void Init(byte[] mac)
            {
                WriteWord(InitBlock + 0x00, 0x0000); // MODE = normal (no promiscuous, no loopback)
                WriteWord(InitBlock + 0x02, (ushort)(mac[0] | (mac[1] << 8)));
                WriteWord(InitBlock + 0x04, (ushort)(mac[2] | (mac[3] << 8)));
                WriteWord(InitBlock + 0x06, (ushort)(mac[4] | (mac[5] << 8)));
                for (uint i = 0; i < 8; i += 2) WriteWord(InitBlock + 0x08 + i, 0xFFFF); // all multicast
                WriteWord(InitBlock + 0x10, (ushort)(RxRing & 0xFFFF));
                WriteWord(InitBlock + 0x12, (ushort)(((RxRing >> 16) & 0xFF) | (RxRingLen << 13)));
                WriteWord(InitBlock + 0x14, (ushort)(TxRing & 0xFFFF));
                WriteWord(InitBlock + 0x16, (ushort)(((TxRing >> 16) & 0xFF) | (TxRingLen << 13)));
                for (int i = 0; i < 8; i++)
                {
                    uint desc = RxRing + (uint)(i * 8);
                    uint buf = RxBufBase + (uint)(i * RxBufSize);
                    WriteWord(desc + 0, (ushort)(buf & 0xFFFF));
                    WriteWord(desc + 2, (ushort)(0x8000 | ((buf >> 16) & 0xFF))); // OWN = LANCE
                    WriteWord(desc + 4, (ushort)(0xF000 | ((-RxBufSize) & 0x0FFF)));
                    WriteWord(desc + 6, 0);
                }
                for (uint i = 0; i < 8; i += 2) WriteWord(TxRing + i, 0);

                WriteCsr(0, 0x0004); // STOP
                WriteCsr(1, (ushort)(InitBlock & 0xFFFF));
                WriteCsr(2, (ushort)((InitBlock >> 16) & 0xFF));
                WriteCsr(3, 0x0000);
                WriteCsr(0, 0x0001); // INIT
                Assert.That(ReadCsr(0) & 0x0100, Is.Not.Zero, "IDON after INIT");
                WriteCsr(0, 0x0100);
                WriteCsr(0, 0x0042); // STRT + INEA
                Assert.That(ReadCsr(0) & 0x0030, Is.EqualTo(0x0030), "RXON + TXON");
            }

            /// <summary>Puts a frame in the transmit descriptor and lets the LANCE send it.</summary>
            public void Transmit(byte[] frame)
            {
                Array.Copy(frame, 0, Ram, (int)TxBuf, frame.Length);
                WriteWord(TxRing + 0, (ushort)(TxBuf & 0xFFFF));
                WriteWord(TxRing + 2, (ushort)(0x8000 | 0x0300 | ((TxBuf >> 16) & 0xFF))); // OWN, STP, ENP
                WriteWord(TxRing + 4, (ushort)(0xF000 | ((-frame.Length) & 0x0FFF)));
                WriteWord(TxRing + 6, 0);
                WriteCsr(0, 0x0048); // TDMD + INEA
                Lance.Tick();
                Assert.That(ReadCsr(0) & 0x0200, Is.Not.Zero, "TINT: the LANCE finished the transmit");
                WriteCsr(0, 0x0240);
            }

            /// <summary>The first frame the LANCE has handed back in the receive ring, without its
            /// 4-byte FCS, or null. MCNT counts the FCS too: the chip model adds the 4 bytes back on
            /// receive (Am7990Lance transmit path comment: "the RX path re-accounts the FCS into MCNT"), so the frame is MCNT - 4.</summary>
            public byte[]? TakeReceived()
            {
                for (int i = 0; i < 8; i++)
                {
                    uint desc = RxRing + (uint)(i * 8);
                    ushort rmd1 = ReadWord(desc + 2);
                    if ((rmd1 & 0x8000) == 0 && (rmd1 & 0x0300) == 0x0300)
                    {
                        int mcnt = (ReadWord(desc + 6) & 0x0FFF) - 4;
                        uint buf = RxBufBase + (uint)(i * RxBufSize);
                        byte[] pkt = new byte[mcnt];
                        Array.Copy(Ram, (int)buf, pkt, 0, mcnt);
                        WriteWord(desc + 2, (ushort)(0x8000 | ((buf >> 16) & 0xFF)));
                        WriteWord(desc + 6, 0);
                        return pkt;
                    }
                }
                return null;
            }

            private void WriteWord(uint addr, ushort val)
            {
                Ram[addr] = (byte)(val & 0xFF);
                Ram[addr + 1] = (byte)(val >> 8);
            }

            private ushort ReadWord(uint addr)
            {
                return (ushort)(Ram[addr] | (Ram[addr + 1] << 8));
            }

            private void WriteCsr(ushort csr, ushort value)
            {
                Lance.Write(BaseAddr + 2, (byte)(csr & 0xFF));
                Lance.Write(BaseAddr + 3, (byte)(csr >> 8));
                Lance.Write(BaseAddr + 0, (byte)(value & 0xFF));
                Lance.Write(BaseAddr + 1, (byte)(value >> 8));
            }

            private ushort ReadCsr(ushort csr)
            {
                Lance.Write(BaseAddr + 2, (byte)(csr & 0xFF));
                Lance.Write(BaseAddr + 3, (byte)(csr >> 8));
                return (ushort)(Lance.Read(BaseAddr + 0) | (Lance.Read(BaseAddr + 1) << 8));
            }
        }

        /// <summary>An IPv4 frame to <paramref name="dst"/> from another station, <paramref name="length"/> bytes.</summary>
        private static byte[] FrameTo(byte[] dst, int length, byte seed)
        {
            byte[] f = new byte[length];
            Array.Copy(dst, f, 6);
            f[6] = 0x02; f[7] = 0x00; f[8] = 0x4C; f[9] = 0x4F; f[10] = 0x4F; f[11] = seed;
            f[12] = 0x08; f[13] = 0x00;
            for (int i = 14; i < length; i++) f[i] = (byte)(seed + i);
            return f;
        }

        [Test]
        public void TheBackendIsToldTheCardAddressBeforeTheCardSendsAndAgainWhenTheGuestChangesIt()
        {
            // A pcap backend passes unicast only for card addresses it knows. Measured 2026-11-23:
            // Windows still had this card's address in its ARP cache, and every ping was dropped
            // until SINTRAN sent its first frame. The link must give the backend the LANCE's
            // address (the init block's PADR) as soon as it has one, on the polling thread, and
            // move it when the guest loads a new one.
            Station s = new Station("le-test", CardMac);
            FakeEthernetBackend backend = new FakeEthernetBackend();
            Thread attacher = new Thread(() => s.Link.Attach(backend, "fake", out _));
            attacher.Start();
            attacher.Join();
            int me = Environment.CurrentManagedThreadId;
            Assert.That(backend.AddressCalls, Is.Empty, "nothing is told off the polling thread");

            s.Link.Clock();
            Assert.That(backend.AddressCalls, Is.EqualTo(new[] { "add 08:00:26:d2:00:00@" + me }));
            Assert.That(backend.Sent, Is.Empty, "the card has sent nothing yet");

            byte[] next = { 0x08, 0x00, 0x26, 0xD2, 0x00, 0x01 };
            s.Init(next);
            s.Link.Clock();
            Assert.That(backend.AddressCalls, Is.EqualTo(new[]
            {
                "add 08:00:26:d2:00:00@" + me,
                "remove 08:00:26:d2:00:00@" + me,
                "add 08:00:26:d2:00:01@" + me,
            }));

            s.Init(next);
            s.Link.Clock();
            Assert.That(backend.AddressCalls.Length, Is.EqualTo(3), "the same address again is not told twice");
        }

        [Test]
        public void AReceivedFrameWaitsForThePollAndIsHandedOverOnThePollingThread()
        {
            Station s = new Station("le-test", CardMac);
            FakeEthernetBackend backend = new FakeEthernetBackend();
            Assert.That(s.Link.Attach(backend, "fake", out string message), Is.True, message);

            byte[] frame = FrameTo(CardMac, 98, 0x10);
            Thread wire = new Thread(() => backend.Inject(frame, frame.Length));
            wire.Start();
            wire.Join();
            int wireThread = wire.ManagedThreadId;

            s.Lance.Tick();
            Assert.That(s.TakeReceived(), Is.Null, "nothing may reach the LANCE before the link polls");
            Assert.That(backend.Waiting, Is.EqualTo(1));

            s.Link.Poll();
            s.Lance.Tick();

            Assert.That(s.TakeReceived(), Is.EqualTo(frame), "the frame lands in the receive ring byte for byte");
            Assert.That(backend.DeliveryThreadId, Is.EqualTo(Environment.CurrentManagedThreadId),
                "handed over on the polling (emulation) thread");
            Assert.That(backend.DeliveryThreadId, Is.Not.EqualTo(wireThread));
        }

        [Test]
        public void ClockPollsEveryPollIntervalClocksAndNotSooner()
        {
            Station s = new Station("le-test", CardMac);
            FakeEthernetBackend backend = new FakeEthernetBackend();
            Assert.That(s.Link.Attach(backend, "fake", out _), Is.True);

            for (int i = 0; i < LanceHostLink.PollIntervalClocks - 1; i++)
            {
                s.Link.Clock();
            }
            Assert.That(backend.Polls, Is.EqualTo(0));
            s.Link.Clock();
            Assert.That(backend.Polls, Is.EqualTo(1));
            for (int i = 0; i < LanceHostLink.PollIntervalClocks; i++)
            {
                s.Link.Clock();
            }
            Assert.That(backend.Polls, Is.EqualTo(2));
        }

        [Test]
        public void AFrameTheLanceTransmitsReachesTheBackend()
        {
            Station s = new Station("le-test", CardMac);
            FakeEthernetBackend backend = new FakeEthernetBackend();
            Assert.That(s.Link.Attach(backend, "fake", out _), Is.True);

            byte[] frame = FrameTo(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, 74, 0x20);
            Array.Copy(CardMac, 0, frame, 6, 6);
            s.Transmit(frame);

            byte[][] sent = backend.Sent;
            Assert.That(sent.Length, Is.EqualTo(1));
            Assert.That(sent[0], Is.EqualTo(frame));
            Assert.That(s.Link.Manager.TxFrames, Is.EqualTo(1));
        }

        [Test]
        public void AShortFrameLandsInTheRingPaddedTo60BytesOnce()
        {
            Station s = new Station("le-test", CardMac);
            FakeEthernetBackend backend = new FakeEthernetBackend();
            Assert.That(s.Link.Attach(backend, "fake", out _), Is.True);

            byte[] frame = FrameTo(CardMac, 42, 0x30);
            backend.Inject(frame, frame.Length);
            s.Link.Poll();
            s.Lance.Tick();

            byte[]? got = s.TakeReceived();
            Assert.That(got, Is.Not.Null);
            Assert.That(got!.Length, Is.EqualTo(60));
            for (int i = 0; i < 42; i++) Assert.That(got[i], Is.EqualTo(frame[i]), "byte " + i);
            for (int i = 42; i < 60; i++) Assert.That(got[i], Is.EqualTo(0), "pad byte " + i);
            Assert.That(s.Link.RuntFramesPadded, Is.EqualTo(1));
        }

        [TestCase("192.168.1.10:5010", "tcp:192.168.1.10:5010")]
        [TestCase("relay.example.com:9000", "tcp:relay.example.com:9000")]
        [TestCase("tcp:localhost:3195", "tcp:localhost:3195")]
        [TestCase("listen:3197", "listen:3197")]
        [TestCase("tcp-listen:5010", "tcp-listen:5010")]
        [TestCase("udp", "udp")]
        [TestCase("udp:239.3.9.4:3094", "udp:239.3.9.4:3094")]
        [TestCase("pcap:KM-TEST", "pcap:KM-TEST")]
        [TestCase("pcap:select:192.168.1", "pcap:select:192.168.1")]
        [TestCase("nat", "nat")]
        [TestCase("hub:3094", "hub:3094")]
        // The adapter's Windows interface id, as the old set-up files name it.
        [TestCase("pcap:77EA1A90-3A90-43EA-9DE2-CCCE67E9AA49", @"pcap:\Device\NPF_{77EA1A90-3A90-43EA-9DE2-CCCE67E9AA49}")]
        [TestCase("pcap:{77ea1a90-3a90-43ea-9de2-ccce67e9aa49}", @"pcap:\Device\NPF_{77EA1A90-3A90-43EA-9DE2-CCCE67E9AA49}")]
        [TestCase("  ", "")]
        public void OldAndNewSpellingsTranslate(string typed, string expected)
        {
            Assert.That(LanceHostLink.TranslateSpec(typed), Is.EqualTo(expected));
        }

        [TestCase("listen:3197", typeof(TcpLinkBackend))]
        [TestCase("tcp-listen:5010", typeof(TcpLinkBackend))]
        [TestCase("10.0.0.1:5010", typeof(TcpLinkBackend))]
        [TestCase("tcp:localhost:3195", typeof(TcpLinkBackend))]
        [TestCase("hub:3094", typeof(TcpHubBackend))]
        [TestCase("udp", typeof(UdpMulticastBackend))]
        [TestCase("udp:mcast", typeof(UdpMulticastBackend))]
        [TestCase("udp-mcast:239.3.9.4:3094", typeof(UdpMulticastBackend))]
        [TestCase("nat", typeof(NatEthernetBackend))]
        public void EverySpecMakesTheBackendItNames(string spec, Type expected)
        {
            LanceHostLink.RegisterBackends();
            IEthernetBackend? backend = EthernetBackends.Create(LanceHostLink.TranslateSpec(spec));
            Assert.That(backend, Is.Not.Null, spec);
            Assert.That(backend!.GetType(), Is.EqualTo(expected), spec);
            Assert.That(backend.IsRunning, Is.False, "made, not started");
        }

        [Test]
        public void AnUnknownSpecIsRefusedAndKeepsTheCardOffline()
        {
            Station s = new Station("le-test", CardMac);
            Assert.That(s.Link.Attach("frobnicate", out string message), Is.False);
            Assert.That(message, Does.Contain("frobnicate"));
            Assert.That(s.Link.IsActive, Is.False);
        }

        [Test]
        public void PortForwardsAreAddedListedAndRemovedOnTheNatOnly()
        {
            Station s = new Station("le-test", CardMac);
            Assert.That(s.Link.Forward("tcp 2323 23", out string[] off), Is.False, "no NAT, no forwards");
            Assert.That(off[0], Does.Contain("not on the built-in NAT"));

            // A free port of this computer, on 127.0.0.1 only, so the test opens nothing outward.
            System.Net.Sockets.TcpListener probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Assert.That(s.Link.Attach("nat", out string m), Is.True, m);
            try
            {
                string rule = "tcp 127.0.0.1:" + port + " 23"; // the .ini spelling, spaces for colons
                Assert.That(s.Link.Forward(rule, out string[] added), Is.True, added[0]);
                Assert.That(added[0], Does.StartWith("forward: added tcp:127.0.0.1:" + port + ":"));
                Assert.That(s.Link.Forward("list", out string[] listed), Is.True);
                Assert.That(listed.Length, Is.EqualTo(1));
                Assert.That(listed[0], Does.Contain(":" + port + ":"));
                Assert.That(s.Link.Forward(rule, out string[] again), Is.False, "the same rule twice is refused");
                Assert.That(s.Link.Forward("remove " + rule, out string[] removed), Is.True, removed[0]);
                Assert.That(s.Link.Forward(string.Empty, out string[] none), Is.True);
                Assert.That(none[0], Is.EqualTo("forward: no port forwards."));
            }
            finally
            {
                s.Link.Detach();
            }
        }

        [Test]
        [Timeout(30000)]
        public void TwoLancesOnATcpLinkExchangeFramesBothWays()
        {
            byte[] macB = { 0x08, 0x00, 0x26, 0x64, 0x00, 0x00 };
            Station a = new Station("le-a", CardMac);
            Station b = new Station("le-b", macB);
            try
            {
                Assert.That(a.Link.Attach("listen:0", out string ma), Is.True, ma);
                int port = ((TcpLinkBackend)a.Link.Backend!).Port;
                Assert.That(port, Is.GreaterThan(0));
                Assert.That(b.Link.Attach("127.0.0.1:" + port, out string mb), Is.True, mb); // the old bare HOST:PORT form
                Assert.That(WaitFor(() => ((TcpLinkBackend)a.Link.Backend!).IsLinkUp && ((TcpLinkBackend)b.Link.Backend!).IsLinkUp, 10000), Is.True,
                    "the link comes up");

                byte[] ab = FrameTo(macB, 100, 0x40);
                Array.Copy(CardMac, 0, ab, 6, 6);
                a.Transmit(ab);
                byte[]? atB = null;
                Assert.That(WaitFor(() => { b.Link.Poll(); b.Lance.Tick(); atB = b.TakeReceived(); return atB != null; }, 10000), Is.True,
                    "A's frame reaches B's receive ring");
                Assert.That(atB, Is.EqualTo(ab));

                byte[] ba = FrameTo(CardMac, 64, 0x50);
                Array.Copy(macB, 0, ba, 6, 6);
                b.Transmit(ba);
                byte[]? atA = null;
                Assert.That(WaitFor(() => { a.Link.Poll(); a.Lance.Tick(); atA = a.TakeReceived(); return atA != null; }, 10000), Is.True,
                    "B's frame reaches A's receive ring");
                Assert.That(atA, Is.EqualTo(ba));
            }
            finally
            {
                a.Link.Detach();
                b.Link.Detach();
            }
        }

        /// <summary>Polls a condition with a deadline (no sleep-then-assert).</summary>
        private static bool WaitFor(Func<bool> cond, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                Thread.Sleep(5);
            }
            return cond();
        }
    }
}
