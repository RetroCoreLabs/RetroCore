//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.SPI;
using RetroCore.Chips.Rictor.Spi65;
using NUnit.Framework;

namespace RetroCore.Chips.Rictor.Tests
{
    /// <summary>
    /// Register behaviour of the 65SPI, checked against the 65SPI/B datasheet Rev 4/B 1.1.
    /// </summary>
    [TestFixture]
    [Category("65SPI")]
    public class Spi65Tests
    {
        private const uint Base = 0xFF6C;
        private const double Phi2 = 894_886;

        /// <summary>
        /// A slave that answers each byte with the byte plus one and records what it saw.
        /// </summary>
        private sealed class PlusOne : ISpiDevice
        {
            public List<byte> Seen { get; } = new List<byte>();

            public bool Selected { get; private set; }

            public void SetSelected(bool selected) => Selected = selected;

            public byte Exchange(byte mosi, SpiMode mode)
            {
                Seen.Add(mosi);
                return (byte)(mosi + 1);
            }
        }

        private SpiBus _bus = null!;
        private PlusOne _dev = null!;
        private Spi65Controller _spi = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new SpiBus();
            _dev = new PlusOne();
            _bus.Attach(_dev, 0);
            // 45 MHz external clock: the rate the MOOH SDBOOT loader names for its fast mode.
            _spi = new Spi65Controller(Base, _bus, Phi2, 45_000_000);
        }

        private void Ticks(int n)
        {
            for (int i = 0; i < n; i++)
            {
                _spi.Tick();
            }
        }

        [Test]
        public void Reset_AllZero_ExceptSlaveSelectsHigh()
        {
            Assert.That(_spi.PeekByte(Base + 1), Is.EqualTo(0x00));
            Assert.That(_spi.PeekByte(Base + 2), Is.EqualTo(0x00));
            Assert.That(_spi.PeekByte(Base + 3), Is.EqualTo(0x0F));
            Assert.That(_bus.SelectLineLevels, Is.EqualTo(0xFF));
            Assert.That(_dev.Selected, Is.False);
        }

        [Test]
        public void SlaveSelect_DrivesBusLines_AndReadsBack()
        {
            _spi.WriteByte(Base + 3, 0x0E);
            Assert.That(_dev.Selected, Is.True);
            Assert.That(_spi.ReadByte(Base + 3), Is.EqualTo(0x0E));
            _spi.WriteByte(Base + 3, 0x0F);
            Assert.That(_dev.Selected, Is.False);
        }

        [Test]
        public void DataWrite_InternalClockDivisor0_Takes16Phi2Cycles()
        {
            _spi.WriteByte(Base + 3, 0x0E);
            _spi.WriteByte(Base + 0, 0x40);
            Assert.That(_spi.ReadByte(Base + 1) & 0xA0, Is.EqualTo(0x20), "BSY set, TC clear while shifting");
            Ticks(15);
            Assert.That(_spi.Busy, Is.True, "8 bits at PHI2/2 take 16 cycles");
            Ticks(1);
            Assert.That(_spi.ReadByte(Base + 1) & 0xA0, Is.EqualTo(0x80), "TC set, BSY clear when done");
            Assert.That(_spi.ReadByte(Base + 0), Is.EqualTo(0x41));
            Assert.That(_spi.ReadByte(Base + 1) & 0x80, Is.EqualTo(0x00), "reading data clears TC");
        }

        [Test]
        public void Divisor1_DoublesShiftTime()
        {
            _spi.WriteByte(Base + 2, 0x01);
            _spi.WriteByte(Base + 0, 0x00);
            Ticks(31);
            Assert.That(_spi.Busy, Is.True);
            Ticks(1);
            Assert.That(_spi.Busy, Is.False);
        }

        [Test]
        public void ExternalClock_FinishesWithinOnePhi2Cycle()
        {
            // ECE, divisor 1: 32 external clocks at 45 MHz = 0.71 us, under one 1.12 us PHI2 cycle.
            _spi.WriteByte(Base + 1, 0x04);
            _spi.WriteByte(Base + 2, 0x01);
            _spi.WriteByte(Base + 0, 0x10);
            Assert.That(_spi.Busy, Is.True);
            Ticks(1);
            Assert.That(_spi.Busy, Is.False);
        }

        [Test]
        public void Control_KeepsWritableBits_StatusBitsAreReadOnly()
        {
            _spi.WriteByte(Base + 1, 0xFF);
            Assert.That(_spi.ReadByte(Base + 1), Is.EqualTo(0x5F), "TC (7) and BSY (5) cannot be written");
        }

        [Test]
        public void FastReceive_ReadStartsShiftWithLastWrittenByte()
        {
            _spi.WriteByte(Base + 3, 0x0E);
            _spi.WriteByte(Base + 1, 0x14); // FRX + external clock
            _spi.WriteByte(Base + 0, 0xFF);
            Ticks(1);
            Assert.That(_spi.ReadByte(Base + 0), Is.EqualTo(0x00), "first read returns the byte shifted by the write");
            Assert.That(_spi.Busy, Is.True, "the read started another shift");
            Ticks(1);
            Assert.That(_dev.Seen, Is.EqualTo(new byte[] { 0xFF, 0xFF }), "FRX resends the last byte written");
        }

        [Test]
        public void WithoutFrx_DataReadDoesNotShift()
        {
            _spi.WriteByte(Base + 0, 0x01);
            Ticks(16);
            _spi.ReadByte(Base + 0);
            Assert.That(_spi.Busy, Is.False);
        }

        [Test]
        public void PeekData_DoesNotClearTc_OrStartShift()
        {
            _spi.WriteByte(Base + 3, 0x0E);
            _spi.WriteByte(Base + 1, 0x10);
            _spi.WriteByte(Base + 0, 0x05);
            Ticks(16);
            Assert.That(_spi.PeekByte(Base + 0), Is.EqualTo(0x06));
            Assert.That(_spi.PeekByte(Base + 1) & 0x80, Is.EqualTo(0x80), "peek must not clear TC");
            Assert.That(_spi.Busy, Is.False, "peek must not start an FRX shift");
            _spi.ReadByte(Base + 0);
            Assert.That(_spi.PeekByte(Base + 1) & 0x80, Is.EqualTo(0x00), "a live read does clear TC");
        }

        [Test]
        public void DataWrite_ClearsTc()
        {
            _spi.WriteByte(Base + 0, 0x05);
            Ticks(16);
            Assert.That(_spi.PeekByte(Base + 1) & 0x80, Is.EqualTo(0x80));
            _spi.WriteByte(Base + 0, 0x06);
            Assert.That(_spi.PeekByte(Base + 1) & 0x80, Is.EqualTo(0x00));
        }

        [Test]
        public void WriteWhileBusy_IsRefused()
        {
            _spi.WriteByte(Base + 0, 0x05);
            Assert.Throws<InvalidOperationException>(() => _spi.WriteByte(Base + 0, 0x06));
        }

        [Test]
        public void ShiftWithTmo_IsRefused()
        {
            _spi.WriteByte(Base + 1, 0x08);
            Assert.Throws<NotSupportedException>(() => _spi.WriteByte(Base + 0, 0x06));
        }

        [Test]
        public void Irq_FollowsTcAndIer()
        {
            List<bool> edges = new List<bool>();
            _spi.OnInterrupt += a => edges.Add(a);
            _spi.WriteByte(Base + 1, 0x40); // IER
            _spi.WriteByte(Base + 0, 0x00);
            Ticks(16);
            Assert.That(_spi.InterruptAsserted, Is.True);
            _spi.ReadByte(Base + 0);
            Assert.That(_spi.InterruptAsserted, Is.False);
            Assert.That(edges, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void Irq_FromEnabledIntInput_AndIntStatusReadsInRegister2()
        {
            _spi.WriteByte(Base + 2, 0x03);
            _spi.SetInterruptInput(2, true);
            Assert.That(_spi.ReadByte(Base + 2), Is.EqualTo(0x43), "INT2 in bit 6, divisor in bits 3-0");
            Assert.That(_spi.InterruptAsserted, Is.False, "IEN2 still clear");
            _spi.WriteByte(Base + 3, 0x4F);
            Assert.That(_spi.InterruptAsserted, Is.True);
        }

        [Test]
        public void SdbootPresenceProbe_SeesAnSpiInterface()
        {
            // gitlab.com/tormod/sdboot (mooh branch) spi.s _spi_setup: write SIE $0F and read it back, read data to
            // clear TC, expect TC clear, write data, expect TC still clear right after.
            _spi.WriteByte(Base + 1, 0x00);
            _spi.WriteByte(Base + 3, 0x0F);
            Assert.That(_spi.ReadByte(Base + 3), Is.EqualTo(0x0F));
            _spi.ReadByte(Base + 0);
            Assert.That(_spi.ReadByte(Base + 1) & 0x80, Is.EqualTo(0));
            _spi.WriteByte(Base + 0, 0x00);
            Ticks(4);
            Assert.That(_spi.ReadByte(Base + 1) & 0x80, Is.EqualTo(0));
        }
    }
}
