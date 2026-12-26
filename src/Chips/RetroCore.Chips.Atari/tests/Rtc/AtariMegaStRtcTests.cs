//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Chips.Atari.Rtc;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Rtc
{
    /// <summary>
    /// Tests for the Mega ST RP5C15 RTC: BCD digit decode at the odd-address
    /// register window, even-byte open bus, GEMDOS-epoch year, weekday, the mode
    /// register's bank bit + high-nibble read, and the BANK=1 fake-minute latches.
    /// All time-dependent assertions pin a fixed instant through the injected
    /// time provider.
    /// </summary>
    [TestFixture]
    public class AtariMegaStRtcTests
    {
        // Fixed reference instant: 2026-06-16 14:35:42, a Tuesday.
        private static readonly DateTime Fixed = new DateTime(2026, 6, 16, 14, 35, 42, DateTimeKind.Local);

        private AtariMegaStRtc _rtc = null!;

        [SetUp]
        public void SetUp()
        {
            _rtc = new AtariMegaStRtc(() => Fixed, "TestRTC");
            _rtc.Reset();
        }

        // ── IMemoryDevice bounds ────────────────────────────────────────────

        [Test]
        public void Bounds_AreCorrect()
        {
            Assert.That(_rtc.StartAddress, Is.EqualTo(0xFFFC21u));
            Assert.That(_rtc.EndAddress, Is.EqualTo(0xFFFC3Fu));
            Assert.That(_rtc.Size, Is.EqualTo(0x1Fu));
            Assert.That(_rtc.IsMappedAddress(0xFFFC21), Is.True);
            Assert.That(_rtc.IsMappedAddress(0xFFFC3F), Is.True);
            Assert.That(_rtc.IsMappedAddress(0xFFFC40), Is.False);
            Assert.That(_rtc.IsMappedAddress(0xFFFC20), Is.False);
        }

        // ── BCD digit decode ────────────────────────────────────────────────

        [Test]
        public void TimeDigits_DecodeAsBcd()
        {
            // 14:35:42 → sec 42, min 35, hour 14.
            Assert.That(_rtc.ReadByte(0xFFFC21), Is.EqualTo(2), "seconds units");
            Assert.That(_rtc.ReadByte(0xFFFC23), Is.EqualTo(4), "seconds tens");
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(5), "minutes units");
            Assert.That(_rtc.ReadByte(0xFFFC27), Is.EqualTo(3), "minutes tens");
            Assert.That(_rtc.ReadByte(0xFFFC29), Is.EqualTo(4), "hours units");
            Assert.That(_rtc.ReadByte(0xFFFC2B), Is.EqualTo(1), "hours tens");
        }

        [Test]
        public void DateDigits_DecodeAsBcd()
        {
            // 2026-06-16 → day 16, month 06, year (since 1980) = 46.
            Assert.That(_rtc.ReadByte(0xFFFC2F), Is.EqualTo(6), "day units");
            Assert.That(_rtc.ReadByte(0xFFFC31), Is.EqualTo(1), "day tens");
            Assert.That(_rtc.ReadByte(0xFFFC33), Is.EqualTo(6), "month units");
            Assert.That(_rtc.ReadByte(0xFFFC35), Is.EqualTo(0), "month tens");
            Assert.That(_rtc.ReadByte(0xFFFC37), Is.EqualTo(6), "year units (2026-1980=46)");
            Assert.That(_rtc.ReadByte(0xFFFC39), Is.EqualTo(4), "year tens (2026-1980=46)");
        }

        [Test]
        public void Weekday_IsZeroBasedSunday()
        {
            // 2026-06-16 is a Tuesday → 2.
            Assert.That(_rtc.ReadByte(0xFFFC2D), Is.EqualTo((int)DayOfWeek.Tuesday));
            Assert.That(_rtc.ReadByte(0xFFFC2D), Is.EqualTo(2));
        }

        // ── Even bytes are open bus ─────────────────────────────────────────

        [Test]
        [TestCase(0xFFFC22u)]
        [TestCase(0xFFFC24u)]
        [TestCase(0xFFFC3Eu)]
        public void EvenBytes_ReadOpenBus(uint address)
        {
            Assert.That(_rtc.ReadByte(address), Is.EqualTo(0xFF));
        }

        // ── Mode register / bank ────────────────────────────────────────────

        [Test]
        public void ModeRegister_ReadHasHighNibbleSet()
        {
            _rtc.WriteByte(0xFFFC3B, 0x01);   // bank=1
            // Read returns (mode & 0x0F) | 0xF0.
            Assert.That(_rtc.ReadByte(0xFFFC3B), Is.EqualTo(0xF1));
        }

        [Test]
        public void Bank1_MinutesReturnFakeLatches()
        {
            _rtc.WriteByte(0xFFFC3B, 0x01);   // BANK = 1
            _rtc.WriteByte(0xFFFC25, 0x0A);   // fake AM  → (0x0A & 0x0F) | 0xF0 = 0xFA
            _rtc.WriteByte(0xFFFC27, 0x0B);   // fake AMZ → 0xFB
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(0xFA), "BANK=1 minutes units returns the fake-AM latch");
            Assert.That(_rtc.ReadByte(0xFFFC27), Is.EqualTo(0xFB), "BANK=1 minutes tens returns the fake-AMZ latch");
        }

        [Test]
        public void Bank0_IgnoresTimeDigitWrites()
        {
            // In BANK=0 the clock is host-driven; writing a time digit is ignored.
            _rtc.WriteByte(0xFFFC21, 0x09);
            Assert.That(_rtc.ReadByte(0xFFFC21), Is.EqualTo(2), "seconds units stays the host value, not the written 9");
        }

        // ── Diagnostic read counter ─────────────────────────────────────────

        [Test]
        public void RegisterReadCount_CountsRegisterReads_NotPeeks()
        {
            _rtc.ReadByte(0xFFFC21);
            _rtc.ReadByte(0xFFFC23);
            Assert.That(_rtc.RegisterReadCount, Is.EqualTo(2));

            _rtc.PeekByte(0xFFFC21);   // peek must not advance the counter
            Assert.That(_rtc.RegisterReadCount, Is.EqualTo(2));
        }
    }
}
