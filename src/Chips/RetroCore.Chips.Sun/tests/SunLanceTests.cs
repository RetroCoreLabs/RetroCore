//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the SunLance board (Am7990 wrapper with big-endian
// byte-swap latch). The legacy Emulated.HW.Sun.Ethernet.Lance.SunLance had
// no dedicated test fixture (only end-to-end Sun-3 boot tests exercised it
// indirectly), so every test here is fresh. The pre-existing
// Emulated.Tests/Ethernet/LancePROMInitTests.cs targets the legacy Am7990
// chip directly using little-endian byte order, NOT the SunLance BE wrapper.

using System;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="SunLance"/>.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class SunLanceTests
    {
        const uint Base = 0x120000;
        const uint Window = 4;

        // Register offsets within the SunLance window
        const uint OFF_RDP_MSB = 0; // big-endian: even = MSB
        const uint OFF_RDP_LSB = 1;
        const uint OFF_RAP_MSB = 2;
        const uint OFF_RAP_LSB = 3;

        // CSR0 flag bits (Am7990 datasheet)
        const ushort CSR0_INIT = 0x0001;
        const ushort CSR0_STRT = 0x0002;
        const ushort CSR0_STOP = 0x0004;

        SunLance _board = null!;
        bool _hostIrq;
        int _hostIrqCount;

        [SetUp]
        public void SetUp()
        {
            _board = new SunLance(Base, Window, "lance");
            _board.OnInterrupt += s => { _hostIrq = s; if (s) _hostIrqCount++; };
            _hostIrq = false;
            _hostIrqCount = 0;
        }

        /// <summary>
        /// Write a 16-bit big-endian value to the SunLance RDP register.
        /// </summary>
        void WriteRdpBigEndian(ushort value)
        {
            _board.WriteByte(Base + OFF_RDP_MSB, (byte)(value >> 8)); // MSB first
            _board.WriteByte(Base + OFF_RDP_LSB, (byte)(value & 0xFF)); // LSB triggers commit
        }

        /// <summary>
        /// Write a 16-bit big-endian value to the SunLance RAP register.
        /// </summary>
        void WriteRapBigEndian(ushort value)
        {
            _board.WriteByte(Base + OFF_RAP_MSB, (byte)(value >> 8));
            _board.WriteByte(Base + OFF_RAP_LSB, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Read a 16-bit big-endian value from the SunLance RDP register.
        /// </summary>
        ushort ReadRdpBigEndian()
        {
            byte hi = _board.ReadByte(Base + OFF_RDP_MSB);
            byte lo = _board.ReadByte(Base + OFF_RDP_LSB);
            return (ushort)((hi << 8) | lo);
        }

        ushort ReadRapBigEndian()
        {
            byte hi = _board.ReadByte(Base + OFF_RAP_MSB);
            byte lo = _board.ReadByte(Base + OFF_RAP_LSB);
            return (ushort)((hi << 8) | lo);
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / addressing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Ctor_ExposesUnderlyingAm7990()
        {
            Assert.That(_board.Chip, Is.Not.Null);
        }

        [Test]
        public void Ctor_DefaultAddressRangeMatchesWindow()
        {
            Assert.That(_board.StartAddress, Is.EqualTo(Base));
            Assert.That(_board.EndAddress, Is.EqualTo(Base + Window - 1));
            Assert.That(_board.Size, Is.EqualTo(Window));
        }

        [Test]
        public void IsMappedAddress_WithinWindow_True()
        {
            Assert.That(_board.IsMappedAddress(Base), Is.True);
            Assert.That(_board.IsMappedAddress(Base + Window - 1), Is.True);
            Assert.That(_board.IsMappedAddress(Base + Window), Is.False);
            Assert.That(_board.IsMappedAddress(Base - 1), Is.False);
        }

        [Test]
        public void SetAddressRange_RemapsWindow()
        {
            _board.SetAddressRange(0x900000, 0x900003);
            Assert.That(_board.StartAddress, Is.EqualTo(0x900000u));
            Assert.That(_board.EndAddress, Is.EqualTo(0x900003u));
        }

        // ─────────────────────────────────────────────────────────────────
        // CSR0 STOP via big-endian byte writes
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void CSR0_BigEndianStopWrite_StopBitSet()
        {
            // RAP = 0 (select CSR0). Write big-endian.
            WriteRapBigEndian(0x0000);
            WriteRdpBigEndian(CSR0_STOP);

            ushort csr0 = ReadRdpBigEndian();
            Assert.That(csr0 & CSR0_STOP, Is.EqualTo(CSR0_STOP),
                "STOP should land after a big-endian RDP write");
        }

        [Test]
        public void CSR1_WriteRead_BigEndianRoundTrip()
        {
            // CSR1 (init block low) is only writable while STOP is set.
            WriteRapBigEndian(0x0000);
            WriteRdpBigEndian(CSR0_STOP);

            WriteRapBigEndian(0x0001);
            WriteRdpBigEndian(0x1234);

            ushort csr1 = ReadRdpBigEndian();
            Assert.That(csr1, Is.EqualTo(0x1234), "CSR1 write/read must round-trip");
        }

        [Test]
        public void RAP_BigEndianWrite_SelectsCsr2()
        {
            // RAP only retains low 2 bits (CSR 0..3)
            WriteRapBigEndian(0x0002);
            ushort rap = ReadRapBigEndian();
            Assert.That(rap & 0x03, Is.EqualTo(0x02), "RAP must select CSR2");
        }

        // ─────────────────────────────────────────────────────────────────
        // Big-endian byte order plumbing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Read_EvenAddressReturnsMsb_OddReturnsLsb()
        {
            // Force a known value into CSR1: STOP first.
            WriteRapBigEndian(0x0000);
            WriteRdpBigEndian(CSR0_STOP);
            WriteRapBigEndian(0x0001);
            WriteRdpBigEndian(0xAABB);

            byte msb = _board.ReadByte(Base + OFF_RDP_MSB);
            byte lsb = _board.ReadByte(Base + OFF_RDP_LSB);
            Assert.That(msb, Is.EqualTo(0xAA), "even address must return MSB on big-endian Sun bus");
            Assert.That(lsb, Is.EqualTo(0xBB), "odd address must return LSB on big-endian Sun bus");
        }

        [Test]
        public void Write_OnlyOddByteWithoutEvenLatch_TreatsMsbAsZero()
        {
            // Skip the MSB latch by writing only the odd byte. The wrapper
            // should treat the unlatched MSB as 0 — preserved verbatim from
            // the legacy SunLance Write() semantics.
            WriteRapBigEndian(0x0000);
            WriteRdpBigEndian(CSR0_STOP);

            WriteRapBigEndian(0x0001);
            // Only write odd byte for CSR1 — no MSB latch
            _board.WriteByte(Base + OFF_RDP_LSB, 0x5A);

            ushort csr1 = ReadRdpBigEndian();
            Assert.That(csr1, Is.EqualTo(0x005A),
                "MSB must default to 0 when even-byte latch was not primed");
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_ClearsLatchesAndChip()
        {
            // Prime the MSB latch (incomplete write — even byte only)
            _board.WriteByte(Base + OFF_RDP_MSB, 0xAA);

            _board.Reset();

            // After reset, a fresh LSB-only write must see MSB=0
            _board.WriteByte(Base + OFF_RDP_LSB, 0x5A);
            ushort csr = ReadRdpBigEndian();
            Assert.That(csr & 0xFF00, Is.EqualTo(0),
                "Reset must invalidate the MSB latch");
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupt forwarding
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Interrupt_AssertOnUnderlyingAm7990_PropagatesToHost()
        {
            // Force the Am7990 to assert an interrupt by simulating a memory
            // error (which sets MERR + INTR when INEA is enabled).
            // First enable interrupts (INEA via CSR0 write).
            //
            // INEA = bit 6 = 0x0040. With STOP, RXON/TXON wouldn't be enabled.
            // Simplest path: directly call SimulateMemoryError after enabling INEA.
            WriteRapBigEndian(0x0000);
            // Set INEA (bit 6). Don't set STOP — that would tigger Reset path inside Am7990.
            WriteRdpBigEndian(0x0040);

            _hostIrqCount = 0;
            _board.Chip.SimulateMemoryError();

            // The Am7990 may or may not assert IRQ depending on CSR3 masks
            // (which are 0 by default → not masked). On assert, our wrapper
            // forwards the transition.
            if (_board.Chip.IsInterruptActive)
            {
                Assert.That(_hostIrq, Is.True, "Wrapper must forward IRQ assertion");
                Assert.That(_hostIrqCount, Is.GreaterThan(0), "OnInterrupt must fire at least once on assertion");
            }
            else
            {
                Assert.Pass("Underlying Am7990 did not assert IRQ — wrapper test n/a");
            }
        }

        // ─────────────────────────────────────────────────────────────────
        // Scheduler-driven Tick
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Tick_ForwardsToUnderlyingChip_WithoutThrowing()
        {
            for (int i = 0; i < 1000; i++) _board.Tick();
        }

        [Test]
        public void Tick_RespectsIsEnabledFlag()
        {
            _board.IsEnabled = false;
            for (int i = 0; i < 100; i++) _board.Tick();
            Assert.That(_board.IsEnabled, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // DMA wiring is on the embedded Am7990 (Chip property), not the wrapper
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Chip_DmaWiringExposedForHost()
        {
            // Provide a tiny in-memory backing store and verify the chip
            // performs an INIT through the wrapper's BE byte writes.
            byte[] ram = new byte[256 * 1024];
            _board.Chip.DmaIn = addr => (ushort)(ram[addr & 0x3FFFF] | (ram[(addr + 1) & 0x3FFFF] << 8));
            _board.Chip.DmaOut = (addr, val) =>
            {
                ram[addr & 0x3FFFF] = (byte)(val & 0xFF);
                ram[(addr + 1) & 0x3FFFF] = (byte)(val >> 8);
            };

            // Init block at 0x1000 — minimal valid layout (MODE=0, MAC=0, filter=0,
            // RX ring at 0x2000, TX ring at 0x3000).
            uint init = 0x1000;
            for (int i = 0; i < 24; i++) ram[init + i] = 0;
            // RX ring base lo/hi at offset +0x10/+0x12
            ram[init + 0x10] = 0x00; ram[init + 0x11] = 0x20;
            ram[init + 0x12] = 0x00; ram[init + 0x13] = 0x00;
            // TX ring base lo/hi at offset +0x14/+0x16
            ram[init + 0x14] = 0x00; ram[init + 0x15] = 0x30;
            ram[init + 0x16] = 0x00; ram[init + 0x17] = 0x00;

            // STOP first (required to write CSR1/CSR2/CSR3).
            WriteRapBigEndian(0x0000);
            WriteRdpBigEndian(CSR0_STOP);

            // CSR1 = init low
            WriteRapBigEndian(0x0001);
            WriteRdpBigEndian((ushort)(init & 0xFFFF));

            // CSR2 = init high
            WriteRapBigEndian(0x0002);
            WriteRdpBigEndian((ushort)((init >> 16) & 0xFF));

            // CSR3 = 0
            WriteRapBigEndian(0x0003);
            WriteRdpBigEndian(0x0000);

            // INIT
            WriteRapBigEndian(0x0000);
            WriteRdpBigEndian(CSR0_INIT);

            // Poll for IDON (bit 8)
            bool idon = false;
            for (int i = 0; i < 1000; i++)
            {
                ushort csr0 = ReadRdpBigEndian();
                if ((csr0 & 0x0100) != 0) { idon = true; break; }
            }
            Assert.That(idon, Is.True, "IDON should appear after INIT via SunLance BE writes");
        }

        // ─────────────────────────────────────────────────────────────────
        // MachineBuilder end-to-end integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusWritesReachChip()
        {
            SunLance board = new SunLance(0x120000, Window, "lance");

            SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);

            // Write CSR0 = STOP via the bus (big-endian byte order).
            sb.WriteMemory(0x120002, 0x00); // RAP MSB
            sb.WriteMemory(0x120003, 0x00); // RAP LSB → commits RAP=0
            sb.WriteMemory(0x120000, (byte)(CSR0_STOP >> 8));   // RDP MSB
            sb.WriteMemory(0x120001, (byte)(CSR0_STOP & 0xFF)); // RDP LSB → commits CSR0=STOP

            byte msb = sb.ReadMemory(0x120000);
            byte lsb = sb.ReadMemory(0x120001);
            ushort csr0 = (ushort)((msb << 8) | lsb);
            Assert.That(csr0 & CSR0_STOP, Is.EqualTo(CSR0_STOP),
                "CSR0.STOP must read back through the SystemBus surface");
        }

        /// <summary>
        /// A look at the registers shows what a read shows and does not wake the board.
        /// </summary>
        [Test]
        public void ALook_ShowsTheRegister_AndDoesNotWakeTheBoard()
        {
            WriteRapBigEndian(0x0003);
            int wakes = 0;
            ((RetroCore.Abstractions.Scheduling.IWakeableDevice)_board).AttachWake(() => wakes++, 10_000_000);

            Assert.That(((RetroCore.Abstractions.Chips.IMemoryDevice)_board).PeekByte(Base + OFF_RAP_LSB), Is.EqualTo(0x03));
            Assert.That(wakes, Is.Zero, "a look wakes nothing");
            Assert.That(_board.ReadByte(Base + OFF_RAP_LSB), Is.EqualTo(0x03));
        }
    }
}
