//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// PURPOSE: Phase 0 of the ND Ethernet II HLE controller plan - prove the native HLE card
// (NDBusEthernetIIHle) can JOIN a TCP Ethernet hub and receive frames at its network boundary,
// with NO SINTRAN boot. This is the connectivity foundation the later phases build on: once the
// card sits on a real TCP segment, the [Explicit] two-node harness can drive a full connect-to
// against a live peer instead of only the in-process wire.
//
// SCOPE, stated honestly: these tests exercise the card's host-network side (the shared
// LanceHostLink: RetroIO backend -> EthernetManager -> LANCE.EnqueueReceivedPacket). They do NOT
// drive the LANCE DMA / guest ring - that needs SINTRAN and is validated by
// Nd100TwoNodeEthernetIIHleHarnessTests. Frames the card SENDS need the LANCE to transmit, which
// needs the guest's ring; that direction is covered on a bare LANCE by LanceHostLinkTests.
//
// The hermetic test stands up RetroIO's TCP hub (hub:PORT) on an ephemeral port and puts the card
// on it with the same --net= value an INI line uses (tcp:127.0.0.1:PORT). The [Explicit] test
// dials the operator-run Xmsg.Hub on 127.0.0.1:5010; the handshake is byte-identical
// (['R','E','T','H',version], any version >= 1 accepted).
//

using System;
using System.Diagnostics;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;   // MachineEnvironment
using RetroCore.Buses.NDBus;     // NDBusEthernetIIHle
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                 // Logger, Numeric
using RetroCore.Machines.ND100;   // ND100Machine
using NUnit.Framework;
using RetroIO.Network.Ethernet;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100EthernetIIHleHubJoinTests
    {
        private const uint MemoryKB = 512;   // enough to build the bus + devices; no boot here

        // ---------------------------------------------------------------------------------------
        // Hermetic: HLE card joins a local TCP hub and a frame from another member reaches it.
        // ---------------------------------------------------------------------------------------

        [Test]
        [Timeout(30000)]
        public void HleCard_JoinsTcpHub_AndAFrameFromAnotherMemberReachesTheLance()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            TcpHubBackend hub = new TcpHubBackend(0);
            hub.Start();
            int hubPort = hub.Port;
            Assert.That(hubPort, Is.GreaterThan(0), "the hub should bind an ephemeral port");

            ND100Machine machine = BuildMachineWithHleCard(out NDBusEthernetIIHle card);
            TcpLinkBackend peer = new TcpLinkBackend(false, "127.0.0.1", hubPort);

            byte[]? rxAtLance = null;
            card.Lance.OnPacketReceive += (data, len) =>
            {
                byte[] copy = new byte[len];
                Array.Copy(data, copy, len);
                rxAtLance = copy;
            };

            try
            {
                Assert.That(card.AttachNetwork("tcp:127.0.0.1:" + hubPort, out string message), Is.True, message);
                peer.Start();

                Assert.That(WaitFor(() => hub.MemberCount == 2 && peer.IsLinkUp, 8000), Is.True,
                    "both the card's link and the peer should be members of the hub");
                Assert.That(card.NetworkDescription, Does.Contain(hubPort.ToString()),
                    "the card reports the TCP hub endpoint it joined");

                // peer -> hub -> card. Nothing reaches the LANCE until the card polls (here the test
                // thread plays the emulation thread and calls PollNetwork, as the card's Clock does).
                byte[] toCard = MakeEthFrame(dst: 0x11, src: 0x22, type: 0x0800, payloadLen: 46);
                peer.Send(toCard, 0, toCard.Length);
                Assert.That(WaitFor(() => { card.PollNetwork(); return rxAtLance != null; }, 8000), Is.True,
                    "a frame the peer put on the hub must reach the card's LANCE");
                Assert.That(rxAtLance, Is.EqualTo(toCard), "the card must receive the peer's frame byte-identical");
            }
            finally
            {
                try { card.DetachNetwork(); } catch (Exception) { }
                try { peer.Stop(); } catch (Exception) { }
                try { hub.Stop(); } catch (Exception) { }
            }
        }

        // ---------------------------------------------------------------------------------------
        // Live: dial the operator-run Xmsg.Hub on 127.0.0.1:5010. Explicit so CI never depends on
        // an external process; run it by hand when the hub is up to confirm real interop.
        // ---------------------------------------------------------------------------------------

        [Test]
        [Explicit("Requires the Xmsg.Hub running on 127.0.0.1:5010")]
        [Timeout(20000)]
        public void HleCard_JoinsLiveXmsgHub_On5010()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            ND100Machine machine = BuildMachineWithHleCard(out NDBusEthernetIIHle card);

            try
            {
                Assert.That(card.AttachNetwork("tcp:127.0.0.1:5010", out string message), Is.True, message);
                Assert.That(WaitFor(() => card.NetworkDescription != null && card.NetworkDescription.Contains("5010"), 10000), Is.True,
                    "the card should be on the live hub");
            }
            finally
            {
                try { card.DetachNetwork(); } catch (Exception) { }
            }
        }

        // ---------------------------------------------------------------------------------------
        // helpers
        // ---------------------------------------------------------------------------------------

        /// <summary>Builds an ND100 machine (Test env, no boot) carrying a single native HLE
        /// Ethernet II card at thumbwheel 0, and returns the card.</summary>
        private static ND100Machine BuildMachineWithHleCard(out NDBusEthernetIIHle card)
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            if (!machine.SetCpuConfigValue("memory", MemoryKB.ToString()))
                Assert.Fail("set memory failed");
            if (!machine.ApplyCpuConfig())
                Assert.Fail("ApplyCpuConfig failed");
            card = (NDBusEthernetIIHle)machine.CreateAndRegisterDevice("ETHHLE", 0);
            return machine;
        }

        /// <summary>Builds a minimal Ethernet II frame: 6-byte dst, 6-byte src, 2-byte type, then a
        /// recognisable payload. dst/src bytes are filled with the given seed so frames are distinct.</summary>
        private static byte[] MakeEthFrame(byte dst, byte src, ushort type, int payloadLen)
        {
            byte[] f = new byte[14 + payloadLen];
            for (int i = 0; i < 6; i++) f[i] = (byte)(dst + i);
            for (int i = 0; i < 6; i++) f[6 + i] = (byte)(src + i);
            f[12] = (byte)(type >> 8);
            f[13] = (byte)(type & 0xFF);
            for (int i = 0; i < payloadLen; i++) f[14 + i] = (byte)(0x80 + i);
            return f;
        }

        /// <summary>Polls a condition with a deadline (no sleep-then-assert).</summary>
        private static bool WaitFor(Func<bool> cond, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond()) return true;
                Thread.Sleep(10);
            }
            return cond();
        }
    }
}
