//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the Sun OBIE board (Intel 82586 wrapper with CA /
// RESET / IE gating). Ports the six OBIE-driven PROM tests from
// Emulated.Tests/Ethernet/Intel82586PROMInitTests.cs (which used SunOBIE
// as their driving harness) into a fresh fixture, plus adds OBIE-specific
// CSR semantics and MachineBuilder integration.

using System;
using RetroCore.Chips.Intel;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.SystemBus;
using NUnit.Framework;
using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="SunOBIE"/>.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class SunOBIETests
    {
        const uint OBIE_ADDR = 0x0C0000; // Sun-3 Carrera OBIO base

        // CSR high-byte bit masks (these are bits 15..8 of the 16-bit CSR).
        const byte NORESET_HI = 0x80;
        const byte NOLOOP_HI = 0x40;
        const byte CA_HI = 0x20;
        const byte IE_HI = 0x10;
        const byte INTR_HI = 0x01;

        byte[] _ram = new byte[1024 * 1024]; // 1 MB
        SunOBIE _obie = null!;
        bool _hostIrq;
        int _hostIrqCount;

        ushort DmaRead(uint addr) =>
            (ushort)(_ram[addr & 0xFFFFF] | (_ram[(addr + 1) & 0xFFFFF] << 8));

        void DmaWrite(uint addr, ushort val)
        {
            _ram[addr & 0xFFFFF] = (byte)(val & 0xFF);
            _ram[(addr + 1) & 0xFFFFF] = (byte)(val >> 8);
        }

        void Write24(uint addr, uint val)
        {
            DmaWrite(addr, (ushort)(val & 0xFFFF));
            DmaWrite(addr + 2, (ushort)((val >> 16) & 0xFF));
        }

        [SetUp]
        public void SetUp()
        {
            Array.Clear(_ram, 0, _ram.Length);
            _obie = new SunOBIE(OBIE_ADDR, 2, "obie");
            _obie.Chip.DmaRead = DmaRead;
            _obie.Chip.DmaWrite = DmaWrite;
            _obie.OnInterrupt += s => { _hostIrq = s; if (s) _hostIrqCount++; };
            _hostIrq = false;
            _hostIrqCount = 0;
        }

        // PROM CA pulse: set bit 5, then clear bit 5 of OBIE CSR high byte.
        void PulseCA()
        {
            byte hi = _obie.Read(OBIE_ADDR);
            _obie.Write(OBIE_ADDR, (byte)(hi | CA_HI)); // set CA
            // CA auto-clears in our implementation, but pulse anyway.
            hi = _obie.Read(OBIE_ADDR);
            _obie.Write(OBIE_ADDR, (byte)(hi & ~CA_HI)); // clear CA
        }

        void SetupSCPISCPSCB(uint iscpAddr, uint scbBase, ushort scbOffset)
        {
            uint scpAddr = R.SCP_ADDRESS & 0xFFFFF;
            DmaWrite(scpAddr + R.SCP_SYSBUS, 0x0000); // a bus of 16 bits
            Write24(scpAddr + R.SCP_ISCP_ADDRESS, iscpAddr);

            DmaWrite(iscpAddr + R.ISCP_BUSY, 0x0001);
            DmaWrite(iscpAddr + R.ISCP_SCB_OFFSET, scbOffset);
            Write24(iscpAddr + R.ISCP_SCB_BASE, scbBase);
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / addressing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Ctor_ExposesUnderlyingI82586()
        {
            Assert.That(_obie.Chip, Is.Not.Null);
        }

        [Test]
        public void Ctor_DefaultAddressRangeMatchesWindow()
        {
            Assert.That(_obie.StartAddress, Is.EqualTo(OBIE_ADDR));
            Assert.That(_obie.EndAddress, Is.EqualTo(OBIE_ADDR + 1));
            Assert.That(_obie.Size, Is.EqualTo(2u));
        }

        [Test]
        public void IsMappedAddress_WithinWindow_True()
        {
            Assert.That(_obie.IsMappedAddress(OBIE_ADDR), Is.True);
            Assert.That(_obie.IsMappedAddress(OBIE_ADDR + 1), Is.True);
            Assert.That(_obie.IsMappedAddress(OBIE_ADDR + 2), Is.False);
            Assert.That(_obie.IsMappedAddress(OBIE_ADDR - 1), Is.False);
        }

        [Test]
        public void SetAddressRange_RemapsWindow()
        {
            _obie.SetAddressRange(0x88000, 0x88001);
            Assert.That(_obie.StartAddress, Is.EqualTo(0x88000u));
            Assert.That(_obie.EndAddress, Is.EqualTo(0x88001u));
        }

        [Test]
        public void Ctor_InitialCsrHasOnlyNoloopSet()
        {
            // After construction, CSR = NOLOOP only. NORESET is clear → chip is held in reset.
            byte hi = _obie.Read(OBIE_ADDR);
            byte lo = _obie.Read(OBIE_ADDR + 1);
            Assert.That(hi & NOLOOP_HI, Is.EqualTo(NOLOOP_HI), "NOLOOP must be set");
            Assert.That(hi & NORESET_HI, Is.EqualTo(0), "NORESET must be clear after ctor (chip held in reset)");
            Assert.That(lo, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // CSR write/read semantics
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Csr_WriteHighByte_ReadBack()
        {
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI | IE_HI);
            byte hi = _obie.Read(OBIE_ADDR);
            Assert.That(hi & NORESET_HI, Is.EqualTo(NORESET_HI));
            Assert.That(hi & NOLOOP_HI, Is.EqualTo(NOLOOP_HI));
            Assert.That(hi & IE_HI, Is.EqualTo(IE_HI));
        }

        [Test]
        public void Csr_WriteOutOfRange_Ignored()
        {
            // Writes to offset >= 2 should be ignored (return path).
            _obie.Write(OBIE_ADDR + 2, 0xFF);
            // Reads above the window return 0xFF (out-of-range fallback).
            Assert.That(_obie.Read(OBIE_ADDR + 2), Is.EqualTo(0xFF));
        }

        [Test]
        public void Csr_CaBit_AutoClears()
        {
            // Bring chip out of reset (NORESET=1) so SignalCA does work.
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            // Now set CA. SunOBIE pulses the chip and auto-clears CA.
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI | CA_HI);
            byte hi = _obie.Read(OBIE_ADDR);
            Assert.That(hi & CA_HI, Is.EqualTo(0), "CA must auto-clear after the pulse");
        }

        [Test]
        public void Csr_ReadOnlyBits_NotWritable()
        {
            // INTR (bit 8 of the 16-bit CSR) is read-only. In big-endian high-byte addressing
            // bit 8 reads as bit 0 of the high byte. Writing it via the high byte must not stick.
            _obie.Write(OBIE_ADDR, INTR_HI);
            byte hi = _obie.Read(OBIE_ADDR);
            Assert.That(hi & INTR_HI, Is.EqualTo(0), "INTR is read-only — host cannot set it");
        }

        // ─────────────────────────────────────────────────────────────────
        // RESET signalling
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void NoresetTransition_AssertsAndReleasesChipReset()
        {
            // Start: chip in reset (NORESET=0 after ctor).
            // Move to NORESET=1: chip leaves reset.
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            byte hi = _obie.Read(OBIE_ADDR);
            Assert.That(hi & NORESET_HI, Is.EqualTo(NORESET_HI));

            // Move NORESET back to 0: chip re-enters reset.
            _obie.Write(OBIE_ADDR, NOLOOP_HI);
            hi = _obie.Read(OBIE_ADDR);
            Assert.That(hi & NORESET_HI, Is.EqualTo(0));
        }

        [Test]
        public void Reset_RestoresCsrToNoloopOnly()
        {
            // Set various bits then reset the board.
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI | IE_HI);
            _obie.Reset();
            byte hi = _obie.Read(OBIE_ADDR);
            byte lo = _obie.Read(OBIE_ADDR + 1);
            Assert.That(hi, Is.EqualTo(NOLOOP_HI), "After Reset, only NOLOOP is set");
            Assert.That(lo, Is.EqualTo(0));
        }

        // ─────────────────────────────────────────────────────────────────
        // PROM tests (ported from Emulated.Tests/Ethernet/Intel82586PROMInitTests.cs)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("PROM")]
        public void PROMInit_ResetAndInitialize()
        {
            uint iscpAddr = 0x1000;
            uint scbBase = 0x2000;
            SetupSCPISCPSCB(iscpAddr, scbBase, 0);

            // Hold chip in reset (NORESET clear), then bring it out.
            _obie.Write(OBIE_ADDR, NOLOOP_HI);
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);

            // First CA after reset → triggers init.
            PulseCA();

            Assert.That(DmaRead(iscpAddr + R.ISCP_BUSY), Is.EqualTo(0),
                "PROM expects ISCP BUSY cleared after init CA");

            ushort scbStatus = DmaRead(scbBase + R.SCB_STATUS);
            Assert.That(scbStatus & R.SCB_CX, Is.Not.Zero, "CX set after init");
            Assert.That(scbStatus & R.SCB_CNA, Is.Not.Zero, "CNA set after init");
        }

        [Test]
        [Category("PROM")]
        public void PROMInit_IASetup_SetsMAC()
        {
            uint iscpAddr = 0x1000;
            uint scbBase = 0x2000;
            uint cbAddr = 0x3000;
            SetupSCPISCPSCB(iscpAddr, scbBase, 0);

            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            PulseCA();
            DmaWrite(scbBase + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            PulseCA();

            ushort cbOffset = (ushort)((cbAddr - scbBase) & 0xFFFF);
            DmaWrite(cbAddr + R.CB_STATUS, 0);
            DmaWrite(cbAddr + R.CB_COMMAND, R.CB_EL | R.CB_I | R.CMD_IA_SETUP);
            DmaWrite(cbAddr + R.CB_LINK_OFFSET, R.OFFSET_NONE);
            // MAC 08:00:20:01:02:03 in LE words
            DmaWrite(cbAddr + R.CB_PARAMETERS + 0, 0x0008);
            DmaWrite(cbAddr + R.CB_PARAMETERS + 2, 0x0120);
            DmaWrite(cbAddr + R.CB_PARAMETERS + 4, 0x0302);

            DmaWrite(scbBase + R.SCB_CBL_OFFSET, cbOffset);
            DmaWrite(scbBase + R.SCB_COMMAND, R.CUC_START);
            PulseCA();

            ushort cbStatus = DmaRead(cbAddr + R.CB_STATUS);
            Assert.That(cbStatus & R.CB_C, Is.Not.Zero, "IA-SETUP should complete");
            Assert.That(cbStatus & R.CB_OK, Is.Not.Zero, "IA-SETUP should succeed");

            var mac = _obie.Chip.MacAddress;
            Assert.That(mac[0], Is.EqualTo(0x08));
            Assert.That(mac[1], Is.EqualTo(0x00));
            Assert.That(mac[2], Is.EqualTo(0x20));
            Assert.That(mac[3], Is.EqualTo(0x01));
            Assert.That(mac[4], Is.EqualTo(0x02));
            Assert.That(mac[5], Is.EqualTo(0x03));
        }

        [Test]
        [Category("PROM")]
        public void PROMInit_ErrorCounters_AllZero()
        {
            uint iscpAddr = 0x1000;
            uint scbBase = 0x2000;
            SetupSCPISCPSCB(iscpAddr, scbBase, 0);
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            PulseCA();

            Assert.That(DmaRead(scbBase + R.SCB_CRCERRS), Is.EqualTo(0));
            Assert.That(DmaRead(scbBase + R.SCB_ALNERRS), Is.EqualTo(0));
            Assert.That(DmaRead(scbBase + R.SCB_RSCERRS), Is.EqualTo(0));
            Assert.That(DmaRead(scbBase + R.SCB_OVRNERRS), Is.EqualTo(0));
        }

        [Test]
        [Category("PROM")]
        public void PROMClose_WritesReset()
        {
            uint iscpAddr = 0x1000;
            SetupSCPISCPSCB(iscpAddr, 0x2000, 0);
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            PulseCA();

            // Close: write NOLOOP only (NORESET clear → chip in reset).
            _obie.Write(OBIE_ADDR, NOLOOP_HI);

            byte csrHi = _obie.Read(OBIE_ADDR);
            Assert.That(csrHi & NORESET_HI, Is.Zero, "NORESET should be clear (chip in reset)");
            Assert.That(csrHi & NOLOOP_HI, Is.Not.Zero, "NOLOOP should remain set");
        }

        [Test]
        [Category("PROM")]
        public void PROMTest_Diagnose_Passes()
        {
            uint iscpAddr = 0x1000;
            uint scbBase = 0x2000;
            uint cbAddr = 0x3000;
            SetupSCPISCPSCB(iscpAddr, scbBase, 0);
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            PulseCA();
            DmaWrite(scbBase + R.SCB_COMMAND, R.ACK_CX | R.ACK_CNA);
            PulseCA();

            ushort cbOffset = (ushort)((cbAddr - scbBase) & 0xFFFF);
            DmaWrite(cbAddr + R.CB_STATUS, 0);
            DmaWrite(cbAddr + R.CB_COMMAND, R.CB_EL | R.CB_I | R.CMD_DIAGNOSE);
            DmaWrite(cbAddr + R.CB_LINK_OFFSET, R.OFFSET_NONE);

            DmaWrite(scbBase + R.SCB_CBL_OFFSET, cbOffset);
            DmaWrite(scbBase + R.SCB_COMMAND, R.CUC_START);
            PulseCA();

            ushort cbStatus = DmaRead(cbAddr + R.CB_STATUS);
            Assert.That(cbStatus & R.CB_C, Is.Not.Zero, "DIAGNOSE should complete");
            Assert.That(cbStatus & R.CB_OK, Is.Not.Zero, "DIAGNOSE should pass");
        }

        [Test]
        [Category("PROM")]
        public void PROMInit_InterruptRequiresIE()
        {
            uint iscpAddr = 0x1000;
            SetupSCPISCPSCB(iscpAddr, 0x2000, 0);
            _hostIrqCount = 0;

            // Bring chip out of reset, IE clear.
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            PulseCA();

            Assert.That(_hostIrq, Is.False, "PROM expects no interrupt until IE is set");

            // Now enable IE — INTR is already pending from init.
            _obie.Write(OBIE_ADDR, NORESET_HI | NOLOOP_HI | IE_HI);
            // INTR is bit 8 of the 16-bit CSR → bit 0 of the HIGH byte returned by Read(OBIE_ADDR).
            byte csrHi = _obie.Read(OBIE_ADDR);
            Assert.That(csrHi & INTR_HI, Is.Not.Zero, "INTR should be set (chip fired during init)");
        }

        // ─────────────────────────────────────────────────────────────────
        // Tick / IsEnabled
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Tick_DoesNotThrow()
        {
            for (int i = 0; i < 1000; i++) _obie.Tick();
        }

        [Test]
        public void Tick_RespectsIsEnabledFlag()
        {
            _obie.IsEnabled = false;
            for (int i = 0; i < 100; i++) _obie.Tick();
            Assert.That(_obie.IsEnabled, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder end-to-end integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWritesReachCsr()
        {
            SunOBIE board = new SunOBIE(OBIE_ADDR, 2, "obie");

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);

            // Write CSR high byte = NORESET + NOLOOP via the bus.
            sb.WriteMemory(OBIE_ADDR, NORESET_HI | NOLOOP_HI);
            byte hi = sb.ReadMemory(OBIE_ADDR);
            Assert.That(hi & NORESET_HI, Is.EqualTo(NORESET_HI));
            Assert.That(hi & NOLOOP_HI, Is.EqualTo(NOLOOP_HI));
        }
    }
}
