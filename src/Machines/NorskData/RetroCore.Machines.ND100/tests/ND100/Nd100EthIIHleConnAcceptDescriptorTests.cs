//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100EthIIHleConnAcceptDescriptorTests.cs
// PURPOSE: Pin the Ethernet II HLE card's connection-accept XFSMC descriptor
//          array to the firmware carve, WITHOUT a 12-minute SINTRAN boot.
//
//   The card answers a *XM-ENNS0 connection letter by editing the received
//   message in place and returning it. The 68K firmware does this as ONE XFSMC
//   (function 0x24) multicall whose descriptor array was carved from
//   encos-ser-all-banks-68k.bin @0xBFF8 (skill nd-ethernet-ii sec 8b). Our HLE
//   builds the SAME array in card DRAM (BuildConnAcceptDescriptors).
//
//   These tests build the array in a bare card and assert every word against
//   the carve, so a future edit that drifts from the firmware recipe fails
//   instantly here instead of only showing up as a dead boot. No machine, no
//   disk image, no 68K execution - milliseconds, and NOT [Explicit].
//
//   THE CARVE (each descriptor is a PIOCOS 12-byte block T A D X uaddrHi uaddrLo;
//   XFSMC block format per COSMOS Programmer Guide ND-60.164.3 sec 4.2):
//     #  T                 A       D          X             user32bitAddress
//     0  8    XFSCM        handle  ownSysid   0             0
//     1  7    XFWRI        0       4 (len)    0     (disp)  CA_ACCEPT_P1
//     2  7    XFWRI        0       4 (len)    0xFFFF(disp)  CA_ACCEPT_P2
//     3  0x020C XFSND|SEC  magHi   magLo      ownSysid      0
// ============================================================================

using RetroCore.Buses.NDBus; // NDBusEthernetIIHle
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100EthIIHleConnAcceptDescriptorTests
    {
        // Known test inputs. handle 0xE385 is the real observed XFRRE handle (MESAD); the requester
        // MAGNO is arbitrary-but-realistic. ownSysid is derived by the card (9800 + thumbwheel).
        private const ushort TestHandle = 0xE385;
        private const ushort TestMagA = 0x2648;
        private const ushort TestMagD = 0x0004;

        // The two accept-param buffers and the descriptor array, as fixed by the card.
        private const uint AcceptP1 = 0x1d500;
        private const uint AcceptP2 = 0x1d508;
        private const uint DescArray = 0x1d520;
        private const int DescStride = 12; // bytes per PIOCOS block (6 words)

        /// <summary>Read descriptor <paramref name="index"/> word <paramref name="word"/> (0..5) from card DRAM.</summary>
        private static ushort DescWord(NDBusEthernetIIHle card, int index, int word)
            => card.DebugPeekDramWord(DescArray + (uint)(index * DescStride) + (uint)(word * 2));

        [Test]
        public void OwnSysid_IsNineThousandEightHundredPlusThumbwheel()
        {
            // COSMOS reserves virtual sysids 9800-9803 for the four Ethernet interfaces (skill sec 5).
            // Thumbwheel 0 = 9800 = 0x2648. This is the identity the accept stamps, node-invariantly.
            Assert.That(new NDBusEthernetIIHle(0).OwnSysid, Is.EqualTo((ushort)9800));
            Assert.That(new NDBusEthernetIIHle(1).OwnSysid, Is.EqualTo((ushort)9801));
            Assert.That(new NDBusEthernetIIHle(2).OwnSysid, Is.EqualTo((ushort)9802));
            Assert.That(new NDBusEthernetIIHle(3).OwnSysid, Is.EqualTo((ushort)9803));
        }

        [Test]
        public void BuildConnAcceptDescriptors_MatchesTheFirmwareCarve()
        {
            var card = new NDBusEthernetIIHle(0);
            ushort ownSysid = card.OwnSysid; // 9800 = 0x2648 for thumbwheel 0

            card.BuildConnAcceptDescriptors(ownSysid, TestHandle, TestMagA, TestMagD);

            // Descriptor #0 - XFSCM (8): set the received letter current; carry the card identity in D.
            Assert.That(DescWord(card, 0, 0), Is.EqualTo((ushort)0x0008), "desc0 T must be XFSCM (8)");
            Assert.That(DescWord(card, 0, 1), Is.EqualTo(TestHandle), "desc0 A must be the live handle");
            // desc0 D = 0 (identity NOT stamped here): XFSCM to the ND-100 SINTRAN XMSG reads D as a port;
            // D=ownSysid returned XEIPN (-22) live (measured 2026-08-10). The accept content carries no sysid.
            Assert.That(DescWord(card, 0, 2), Is.EqualTo((ushort)0), "desc0 D must be 0 (identity not used)");
            Assert.That(DescWord(card, 0, 3), Is.EqualTo((ushort)0x0000), "desc0 X");
            Assert.That(DescWord(card, 0, 4), Is.EqualTo((ushort)0x0000), "desc0 uaddrHi");
            Assert.That(DescWord(card, 0, 5), Is.EqualTo((ushort)0x0000), "desc0 uaddrLo");

            // Descriptor #1 - XFWRI (7): overwrite accept param 1 at displacement 0, buffer = CA_ACCEPT_P1.
            Assert.That(DescWord(card, 1, 0), Is.EqualTo((ushort)0x0007), "desc1 T must be XFWRI (7)");
            Assert.That(DescWord(card, 1, 1), Is.EqualTo((ushort)0x0000), "desc1 A");
            Assert.That(DescWord(card, 1, 2), Is.EqualTo((ushort)0x0004), "desc1 D must be length 4");
            Assert.That(DescWord(card, 1, 3), Is.EqualTo((ushort)0x0000), "desc1 X must be displacement 0");
            Assert.That(DescWord(card, 1, 4), Is.EqualTo((ushort)(AcceptP1 >> 16)), "desc1 uaddrHi");
            Assert.That(DescWord(card, 1, 5), Is.EqualTo((ushort)(AcceptP1 & 0xFFFF)), "desc1 uaddrLo");

            // Descriptor #2 - XFWRI (7): append accept param 2 at displacement -1, buffer = CA_ACCEPT_P2.
            Assert.That(DescWord(card, 2, 0), Is.EqualTo((ushort)0x0007), "desc2 T must be XFWRI (7)");
            Assert.That(DescWord(card, 2, 1), Is.EqualTo((ushort)0x0000), "desc2 A");
            Assert.That(DescWord(card, 2, 2), Is.EqualTo((ushort)0x0004), "desc2 D must be length 4");
            Assert.That(DescWord(card, 2, 3), Is.EqualTo((ushort)0xFFFF), "desc2 X must be displacement -1");
            Assert.That(DescWord(card, 2, 4), Is.EqualTo((ushort)(AcceptP2 >> 16)), "desc2 uaddrHi");
            Assert.That(DescWord(card, 2, 5), Is.EqualTo((ushort)(AcceptP2 & 0xFFFF)), "desc2 uaddrLo");

            // Descriptor #3 - XFSND|XFSEC (0x020C): send SECURE to the requester MAGNO, identity in X.
            Assert.That(DescWord(card, 3, 0), Is.EqualTo((ushort)0x020C), "desc3 T must be XFSND|XFSEC (0x020C)");
            Assert.That(DescWord(card, 3, 1), Is.EqualTo(TestMagA), "desc3 A must be MAGNO high");
            Assert.That(DescWord(card, 3, 2), Is.EqualTo(TestMagD), "desc3 D must be MAGNO low");
            // desc3 X = the local SENDING port (0 = default port), NOT the identity: XFSND to the ND-100
            // SINTRAN XMSG reads X as PORTNO; X=ownSysid returns XEIPN (-22) live (measured 2026-08-10).
            Assert.That(DescWord(card, 3, 3), Is.EqualTo((ushort)0), "desc3 X must be the sending port (0 = default port)");
            Assert.That(DescWord(card, 3, 4), Is.EqualTo((ushort)0x0000), "desc3 uaddrHi");
            Assert.That(DescWord(card, 3, 5), Is.EqualTo((ushort)0x0000), "desc3 uaddrLo");
        }
    }
}
