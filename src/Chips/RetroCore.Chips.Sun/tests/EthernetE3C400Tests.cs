//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Behavioural tests for the Sun-2 Multibus 3C400 Ethernet board (thin wrapper
// around the 3Com E3C400 silicon). Focused on the wrapper itself: address
// translation, IRQ forwarding, Reset propagation, IMemoryDevice surface and
// MachineBuilder end-to-end integration. Silicon-level behaviour (CSR set-only
// high byte, RESET edge, transmit/receive paths, MAC filtering, dual A/B
// buffer rotation) is covered by the existing Chips.ThreeCom E3C400 tests.

using System;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.ThreeCom;
using RetroCore.SystemBus;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Behavioural tests for <see cref="EthernetE3C400"/>.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class EthernetE3C400Tests
    {
        const uint BOARD_ADDR = 0xE0000; // Sun-2 Multibus MBMEM base
        const uint BOARD_LEN = 0x2000;   // 8 KB card window

        static readonly byte[] TestMAC = { 0x08, 0x00, 0x20, 0x01, 0x02, 0x03 };
        static readonly byte[] OtherMAC = { 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01 };

        EthernetE3C400 _board = null!;
        bool _hostIrq;
        int _hostIrqAssertCount;
        int _hostIrqDeassertCount;

        [SetUp]
        public void SetUp()
        {
            _board = new EthernetE3C400(BOARD_ADDR, BOARD_LEN, "e3c400", TestMAC);
            _board.OnInterrupt += s =>
            {
                _hostIrq = s;
                if (s) _hostIrqAssertCount++;
                else _hostIrqDeassertCount++;
            };
            _hostIrq = false;
            _hostIrqAssertCount = 0;
            _hostIrqDeassertCount = 0;
        }

        static byte[] BuildFrame(byte[] dstMac, byte[] srcMac, byte[] payload)
        {
            byte[] frame = new byte[14 + payload.Length];
            Array.Copy(dstMac, 0, frame, 0, 6);
            Array.Copy(srcMac, 0, frame, 6, 6);
            frame[12] = 0x08; frame[13] = 0x00; // EtherType = IP
            Array.Copy(payload, 0, frame, 14, payload.Length);
            return frame;
        }

        // ─────────────────────────────────────────────────────────────────
        // Construction / addressing
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Ctor_ExposesUnderlyingE3C400Chip()
        {
            Assert.That(_board.Chip, Is.Not.Null);
            Assert.That(_board.Chip, Is.InstanceOf<E3C400>());
        }

        [Test]
        public void Ctor_AddressRangeMatchesWindow()
        {
            Assert.That(_board.StartAddress, Is.EqualTo(BOARD_ADDR));
            Assert.That(_board.EndAddress, Is.EqualTo(BOARD_ADDR + BOARD_LEN - 1));
            Assert.That(_board.Size, Is.EqualTo(BOARD_LEN));
        }

        [Test]
        public void Ctor_ProgramsFactoryMacIntoChip()
        {
            // Factory MAC is reachable via the AROM at chip-local 0x400..0x405.
            for (int i = 0; i < 6; i++)
                Assert.That(_board.Read(BOARD_ADDR + 0x400 + (uint)i), Is.EqualTo(TestMAC[i]));
        }

        [Test]
        public void IsMappedAddress_WithinWindow_True()
        {
            Assert.That(_board.IsMappedAddress(BOARD_ADDR), Is.True);
            Assert.That(_board.IsMappedAddress(BOARD_ADDR + BOARD_LEN - 1), Is.True);
            Assert.That(_board.IsMappedAddress(BOARD_ADDR + BOARD_LEN), Is.False);
            Assert.That(_board.IsMappedAddress(BOARD_ADDR - 1), Is.False);
        }

        [Test]
        public void SetAddressRange_RemapsWindow()
        {
            _board.SetAddressRange(0x88000, 0x89FFF);
            Assert.That(_board.StartAddress, Is.EqualTo(0x88000u));
            Assert.That(_board.EndAddress, Is.EqualTo(0x89FFFu));
        }

        [Test]
        public void MemoryType_RoundTrips()
        {
            _board.MemoryType = 0x1234;
            Assert.That(_board.MemoryType, Is.EqualTo(0x1234));
        }

        // ─────────────────────────────────────────────────────────────────
        // Address translation — wrapper subtracts StartAddress
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Read_TranslatesAddressToChipLocalOffset()
        {
            // Write a known byte directly into the chip's ARAM (chip-local 0x600).
            // Then read it back through the bus-facing wrapper at BOARD_ADDR + 0x600.
            _board.Chip.Write(0x600, 0x5A);
            byte b = _board.Read(BOARD_ADDR + 0x600);
            Assert.That(b, Is.EqualTo(0x5A));
        }

        [Test]
        public void Write_TranslatesAddressToChipLocalOffset()
        {
            // Write via the wrapper at BOARD_ADDR + 0x600 → expect the chip to
            // see it at chip-local offset 0x600 (ARAM).
            _board.Write(BOARD_ADDR + 0x600, 0xA5);
            Assert.That(_board.Chip.Read(0x600), Is.EqualTo(0xA5));
        }

        [Test]
        public void Read_AromReturnsFactoryMacRegardlessOfWindowBase()
        {
            _board.SetAddressRange(0x88000, 0x89FFF);
            for (int i = 0; i < 6; i++)
                Assert.That(_board.Read(0x88000u + 0x400 + (uint)i), Is.EqualTo(TestMAC[i]));
        }

        [Test]
        public void ReadByte_WriteByte_RoundTrip()
        {
            // ARAM is freely R/W on the chip surface.
            _board.WriteByte(BOARD_ADDR + 0x600, 0x11);
            _board.WriteByte(BOARD_ADDR + 0x601, 0x22);
            Assert.That(_board.ReadByte(BOARD_ADDR + 0x600), Is.EqualTo(0x11));
            Assert.That(_board.ReadByte(BOARD_ADDR + 0x601), Is.EqualTo(0x22));
        }

        // ─────────────────────────────────────────────────────────────────
        // CSR forwarding sanity (delegated to silicon — minimal smoke checks)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void CsrWriteThroughBus_SetsChipHighByteBits()
        {
            // ABSW = 0x40 in CSR high byte (offset 0 inside the CSR region).
            _board.Write(BOARD_ADDR + 0, 0x40);
            Assert.That(_board.Chip.CSR & (ushort)E3C400CsrBits.BufferAInUse, Is.Not.Zero);
        }

        [Test]
        public void CsrResetBit_ClearsEntireCsr_AndDeassertsIrq()
        {
            // Set ABSW + AINT so an interrupt would assert once ABSW is cleared.
            _board.Write(BOARD_ADDR + 0, 0x40); // ABSW
            _board.Write(BOARD_ADDR + 1, 0x47); // AINT + PA=7
            // Forcing a receive would normally assert IRQ; we instead drive the
            // chip's reset edge and verify it clears everything.
            _board.Write(BOARD_ADDR + 0, 0x01); // RESET (CSR bit 8)
            Assert.That(_board.Chip.CSR, Is.EqualTo(0));
            Assert.That(_hostIrq, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Reset
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Reset_DelegatesToChip_AndClearsCsr()
        {
            _board.Write(BOARD_ADDR + 0, 0xC0); // BBSW + ABSW
            _board.Write(BOARD_ADDR + 1, 0xF7); // all IE + PA=7
            Assert.That(_board.Chip.CSR, Is.Not.EqualTo(0));

            _board.Reset();

            Assert.That(_board.Chip.CSR, Is.EqualTo(0));
            Assert.That(_hostIrq, Is.False);
        }

        // ─────────────────────────────────────────────────────────────────
        // Interrupt forwarding (chip → wrapper → host)
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Receive_WithAintEnabled_AssertsHostIrq()
        {
            // Enable ABSW (buffer A available) + AINT + PA=7.
            _board.Write(BOARD_ADDR + 0, 0x40); // ABSW
            _board.Write(BOARD_ADDR + 1, 0x47); // AINT + PA=7

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            bool accepted = _board.Chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(accepted, Is.True);
            Assert.That(_hostIrq, Is.True, "Host IRQ should assert when chip fires");
            Assert.That(_hostIrqAssertCount, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void Receive_WithoutAint_DoesNotAssertHostIrq()
        {
            _board.Write(BOARD_ADDR + 0, 0x40); // ABSW
            _board.Write(BOARD_ADDR + 1, 0x07); // PA=7, no IE bits

            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            _board.Chip.ReceivePacket(frame, 0, frame.Length);

            Assert.That(_hostIrq, Is.False);
            Assert.That(_hostIrqAssertCount, Is.EqualTo(0));
        }

        [Test]
        public void Transmit_WithTintEnabled_AssertsHostIrq()
        {
            // Enable TINT then set TBSW to trigger a transmit edge.
            _board.Write(BOARD_ADDR + 1, 0x20); // TINT
            // Status word in TBUF: first byte offset = 0x7FE (length = 2).
            _board.Write(BOARD_ADDR + 0x800, 0x07);
            _board.Write(BOARD_ADDR + 0x801, 0xFE);
            // Set TBSW (high byte bit 5 = 0x20) → triggers DoTransmit which then
            // clears TBSW and asserts TINT.
            _board.Write(BOARD_ADDR + 0, 0x20);

            Assert.That(_hostIrq, Is.True, "TINT should propagate to the host");
        }

        [Test]
        public void ChipReset_DeassertsHostIrqOnce()
        {
            // Bring up an asserted IRQ first.
            _board.Write(BOARD_ADDR + 0, 0x40); // ABSW
            _board.Write(BOARD_ADDR + 1, 0x47); // AINT + PA=7
            byte[] frame = BuildFrame(TestMAC, OtherMAC, new byte[46]);
            _board.Chip.ReceivePacket(frame, 0, frame.Length);
            Assert.That(_hostIrq, Is.True);

            int assertsBefore = _hostIrqAssertCount;

            // Reset the chip via the wrapper — chip will fire OnInterrupt(false)
            // which propagates to host.
            _board.Reset();

            Assert.That(_hostIrq, Is.False);
            Assert.That(_hostIrqAssertCount, Is.EqualTo(assertsBefore));
        }

        // ─────────────────────────────────────────────────────────────────
        // Tick / IsEnabled
        // ─────────────────────────────────────────────────────────────────

        [Test]
        public void Tick_DoesNotThrow()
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
        // MachineBuilder end-to-end integration
        // ─────────────────────────────────────────────────────────────────

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AttachMemoryDevice_BusRoundTripReachesAram()
        {
            EthernetE3C400 board = new EthernetE3C400(BOARD_ADDR, BOARD_LEN, "e3c400", TestMAC);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);

            // ARAM is freely R/W on the chip surface — round-trip through the bus.
            sb.WriteMemory(BOARD_ADDR + 0x600, 0xCA);
            sb.WriteMemory(BOARD_ADDR + 0x601, 0xFE);
            Assert.That(sb.ReadMemory(BOARD_ADDR + 0x600), Is.EqualTo(0xCA));
            Assert.That(sb.ReadMemory(BOARD_ADDR + 0x601), Is.EqualTo(0xFE));
        }

        [Test]
        [Category("MachineBuilder")]
        public void MachineBuilder_AromReadableThroughBus()
        {
            EthernetE3C400 board = new EthernetE3C400(BOARD_ADDR, BOARD_LEN, "e3c400", TestMAC);

            RetroCore.SystemBus.SystemBus sb = new MachineBuilder().Build();
            sb.AttachMemoryDevice(board);

            for (int i = 0; i < 6; i++)
                Assert.That(sb.ReadMemory(BOARD_ADDR + 0x400 + (uint)i), Is.EqualTo(TestMAC[i]));
        }
    }
}
