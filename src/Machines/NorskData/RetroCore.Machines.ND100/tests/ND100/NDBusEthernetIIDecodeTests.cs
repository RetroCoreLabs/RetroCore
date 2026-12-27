//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: NDBusEthernetIIDecodeTests.cs
// PURPOSE: Unit tests for EthDecode (NDBusEthernetIIDecode.cs) - the human-
//          readable [Flags]-enum register decoders and Ethernet frame decoder
//          used by the ND Ethernet II controller's beautiful logging
//          ([ETH-STATUS] / [ETH-CONTROL] / [ETH-TX] / [ETH-RX]).
// ============================================================================
//

using System;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class NDBusEthernetIIDecodeTests
    {
        // ---- STATUS register -----------------------------------------------------------

        [Test]
        public void DescribeStatus_1001_IsBank16_IntEnabled_Int12Clear()
        {
            // 0x1001 = bank 16 (0x10<<8) + bit0 (int enabled), bit2 (INT12) clear.
            // This is the exact value the live PIOCM start-poll burst read 142x.
            string s = EthDecode.DescribeStatus(0x1001);
            Assert.That(s, Does.Contain("BANK16"));
            Assert.That(s, Does.Contain("IntEnabledOntoBus"));
            Assert.That(s, Does.Contain("INT12=CLEAR"));
            Assert.That(s, Does.Not.Contain("INT12=SET"));
        }

        [Test]
        public void DescribeStatus_1005_ShowsInt12Set()
        {
            // 0x1005 = bank 16 + bit0 + bit2 (INT12 set).
            string s = EthDecode.DescribeStatus(0x1005);
            Assert.That(s, Does.Contain("BANK16"));
            Assert.That(s, Does.Contain("Int12Set"));
            Assert.That(s, Does.Contain("INT12=SET"));
        }

        [Test]
        public void DescribeStatus_Halt_And_Reset()
        {
            // bit5 = Halt, bit4 = Reset Active, bank 0.
            string s = EthDecode.DescribeStatus((1 << 5) | (1 << 4));
            Assert.That(s, Does.Contain("Halt"));
            Assert.That(s, Does.Contain("ResetActive"));
            Assert.That(s, Does.Contain("BANK0"));
        }

        // ---- CONTROL word --------------------------------------------------------------

        [Test]
        public void DescribeControl_09_IsEnableScipInt_And_StartOpcom()
        {
            // 0x0009 = bit0 (Enable SCIP interrupt) + bit3 (Start OPCOM) - the ENNS0 kick.
            string s = EthDecode.DescribeControl(0x0009);
            Assert.That(s, Does.Contain("EnableScipInt"));
            Assert.That(s, Does.Contain("StartOpcom"));
        }

        [Test]
        public void DescribeControl_NdInterrupt_Bit2()
        {
            string s = EthDecode.DescribeControl(1 << 2);
            Assert.That(s, Does.Contain("NdInterrupt"));
        }

        [Test]
        public void DescribeControl_Zero_IsNone()
        {
            // PWCR=0 = INITIATE doorbell - no flag bits set.
            string s = EthDecode.DescribeControl(0x0000);
            Assert.That(s, Does.Contain("(none)"));
        }

        // ---- ETHSTAT (active-low) ------------------------------------------------------

        [Test]
        public void DescribeHwStat_ActiveLow_AllHighMeansNoneAsserted()
        {
            // All bits high -> nothing asserted (active-low).
            string s = EthDecode.DescribeHwStat(0xFFFF);
            Assert.That(s, Does.Contain("none"));
        }

        [Test]
        public void DescribeHwStat_PowerEnableAsserted_WhenBit2Zero()
        {
            // bit2 = 0 (all other significant bits high) -> PowerEnable asserted.
            ushort v = unchecked((ushort)~(1 << 2)); // 0xFFFB
            string s = EthDecode.DescribeHwStat(v);
            Assert.That(s, Does.Contain("PowerEnable"));
        }

        // ---- LANCE CSR0 ----------------------------------------------------------------

        [Test]
        public void DescribeCsr0_0101_IsInit_And_Idon()
        {
            // 0x0101 = INIT (bit0) + IDON (bit8) - the "LANCE initialized" state.
            string s = EthDecode.DescribeCsr0(0x0101);
            Assert.That(s, Does.Contain("Init"));
            Assert.That(s, Does.Contain("Idon"));
        }

        [Test]
        public void DescribeCsr0_0048_IsInea_And_Tdmd()
        {
            // 0x0048 = INEA (bit6) + TDMD (bit3) - the firmware's TX kick.
            string s = EthDecode.DescribeCsr0(0x0048);
            Assert.That(s, Does.Contain("Inea"));
            Assert.That(s, Does.Contain("Tdmd"));
        }

        // ---- LANCE descriptor flags ----------------------------------------------------

        [Test]
        public void DescribeDescFlags_Own_ShowsLanceOwner()
        {
            string s = EthDecode.DescribeDescFlags((ushort)LanceDescFlags.Own);
            Assert.That(s, Does.Contain("Own"));
            Assert.That(s, Does.Contain("owner=LANCE"));
        }

        [Test]
        public void DescribeDescFlags_StpEnp_HostOwned()
        {
            ushort md1 = (ushort)(LanceDescFlags.Stp | LanceDescFlags.Enp); // OWN clear
            string s = EthDecode.DescribeDescFlags(md1);
            Assert.That(s, Does.Contain("Stp"));
            Assert.That(s, Does.Contain("Enp"));
            Assert.That(s, Does.Contain("owner=68K"));
        }

        // ---- monitor code --------------------------------------------------------------

        [Test]
        public void DescribeMonitorCode_KnownValues()
        {
            Assert.That(EthDecode.DescribeMonitorCode(2), Does.Contain("sync/wait"));
            Assert.That(EthDecode.DescribeMonitorCode(3), Does.Contain("READY"));
            Assert.That(EthDecode.DescribeMonitorCode(4), Does.Contain("warm-boot"));
        }

        // ---- MAC formatting ------------------------------------------------------------

        [Test]
        public void FormatMac_ProducesColonSeparatedLowerHex()
        {
            byte[] mac = { 0x08, 0x00, 0x26, 0x64, 0x00, 0x00 };
            Assert.That(EthDecode.FormatMac(mac), Is.EqualTo("08:00:26:64:00:00"));
        }

        [Test]
        public void FormatMac_ShortBuffer_IsSafe()
        {
            byte[] tooShort = { 0x08, 0x00 };
            Assert.That(EthDecode.FormatMac(tooShort), Is.EqualTo("??:??:??:??:??:??"));
        }

        // ---- Ethernet frame decode -----------------------------------------------------

        [Test]
        public void DescribeEthernetFrame_Arp_Broadcast()
        {
            // dst = broadcast, src = 08:00:26:64:00:00, EtherType 0x0806 (ARP).
            byte[] frame = new byte[60];
            for (int i = 0; i < 6; i++) frame[i] = 0xFF;
            frame[6] = 0x08; frame[7] = 0x00; frame[8] = 0x26; frame[9] = 0x64;
            frame[12] = 0x08; frame[13] = 0x06;
            string s = EthDecode.DescribeEthernetFrame(frame);
            Assert.That(s, Does.Contain("DST=ff:ff:ff:ff:ff:ff"));
            Assert.That(s, Does.Contain("SRC=08:00:26:64:00:00"));
            Assert.That(s, Does.Contain("TYPE=0x0806"));
            Assert.That(s, Does.Contain("ARP"));
            Assert.That(s, Does.Contain("frame=60B"));
        }

        [Test]
        public void DescribeEthernetFrame_IPv4_Type()
        {
            byte[] frame = new byte[64];
            frame[12] = 0x08; frame[13] = 0x00; // 0x0800 IPv4
            string s = EthDecode.DescribeEthernetFrame(frame);
            Assert.That(s, Does.Contain("TYPE=0x0800"));
            Assert.That(s, Does.Contain("IPv4"));
        }

        [Test]
        public void DescribeEthernetFrame_802_3_LengthField()
        {
            // type/length field <= 0x05DC is interpreted as an 802.3 LENGTH, not an EtherType.
            byte[] frame = new byte[64];
            frame[12] = 0x00; frame[13] = 0x2E; // 46 = length
            string s = EthDecode.DescribeEthernetFrame(frame);
            Assert.That(s, Does.Contain("802.3 len=46"));
            Assert.That(s, Does.Not.Contain("TYPE="));
        }

        [Test]
        public void DescribeEthernetFrame_UnknownEtherType_ReportedHonestly()
        {
            // A Norsk Data / COSMOS custom EtherType must be reported as "unknown", not guessed.
            byte[] frame = new byte[64];
            frame[12] = 0x88; frame[13] = 0x99;
            string s = EthDecode.DescribeEthernetFrame(frame);
            Assert.That(s, Does.Contain("TYPE=0x8899"));
            Assert.That(s, Does.Contain("unknown"));
        }

        [Test]
        public void DescribeEthernetFrame_Runt_IsSafe()
        {
            byte[] runt = { 0x01, 0x02, 0x03 };
            string s = EthDecode.DescribeEthernetFrame(runt);
            Assert.That(s, Does.Contain("runt"));
        }
    }
}
