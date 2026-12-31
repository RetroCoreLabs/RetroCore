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
        public void Bank1_AlarmMinutes_KeepTheBitsTheyHave()
        {
            _rtc.WriteByte(0xFFFC3B, 0x01);   // BANK = 1
            _rtc.WriteByte(0xFFFC25, 0x0A);   // alarm 1-minute: 4 bits
            _rtc.WriteByte(0xFFFC27, 0x0B);   // alarm 10-minute: 3 bits, so bit 3 is lost
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(0xFA));
            Assert.That(_rtc.ReadByte(0xFFFC27), Is.EqualTo(0xF3));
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

        // ── Bank 1 and the control registers (Ricoh RP/RF/RJ5C15 data sheet, "Address mapping") ──

        // A register number to its address.
        private static uint At(int register) => 0xFFFC21u + (uint)(register * 2);

        /// <summary>
        /// Each bank 1 register keeps the bits it has; a bit that is not there is "always 0 for Read".
        /// </summary>
        /// <param name="register">The register number.</param>
        /// <param name="bits">The bits it has.</param>
        [TestCase(0x0, 0x7, TestName = "ClockOutputSelect")]
        [TestCase(0x2, 0xF, TestName = "Alarm1Minute")]
        [TestCase(0x3, 0x7, TestName = "Alarm10Minute")]
        [TestCase(0x4, 0xF, TestName = "Alarm1Hour")]
        [TestCase(0x5, 0x3, TestName = "Alarm10Hour")]
        [TestCase(0x6, 0x7, TestName = "AlarmWeekday")]
        [TestCase(0x7, 0xF, TestName = "Alarm1Day")]
        [TestCase(0x8, 0x3, TestName = "Alarm10Day")]
        [TestCase(0x9, 0x0, TestName = "NoRegister9")]
        [TestCase(0xA, 0x1, TestName = "HourSystem")]
        [TestCase(0xB, 0x3, TestName = "LeapYearCounter")]
        [TestCase(0xC, 0x0, TestName = "NoRegisterC")]
        public void Bank1_Register_HasTheBitsOfTheDataSheet(int register, int bits)
        {
            _rtc.WriteByte(At(0xD), 0x09);
            _rtc.WriteByte(At(register), 0x0F);
            Assert.That(_rtc.ReadByte(At(register)) & 0x0F, Is.EqualTo(bits));
            _rtc.WriteByte(At(register), 0x00);
            Assert.That(_rtc.ReadByte(At(register)) & 0x0F, Is.EqualTo(0));
        }

        /// <summary>
        /// The mode register has bits 3, 2 and 0.
        /// </summary>
        [Test]
        public void ModeRegister_HasNoBit1()
        {
            _rtc.WriteByte(At(0xD), 0x0F);
            Assert.That(_rtc.ReadByte(At(0xD)) & 0x0F, Is.EqualTo(0x0D));
        }

        /// <summary>
        /// Reset register: "D0=1: Resets all alarm registers". The other bank 1 registers stay, and D0 = 0
        /// does nothing to the alarm.
        /// </summary>
        [Test]
        public void ResetRegister_Bit0_ClearsTheAlarm()
        {
            _rtc.WriteByte(At(0xD), 0x09);
            _rtc.WriteByte(At(0x0), 0x05);
            for (int register = 0x2; register <= 0x8; register++) _rtc.WriteByte(At(register), 0x03);

            _rtc.WriteByte(At(0xF), 0x0E);
            Assert.That(_rtc.ReadByte(At(0x4)) & 0x0F, Is.EqualTo(3), "D0 = 0");

            _rtc.WriteByte(At(0xF), 0x0D);
            for (int register = 0x2; register <= 0x8; register++)
            {
                Assert.That(_rtc.ReadByte(At(register)) & 0x0F, Is.EqualTo(0), $"alarm register {register:X}");
            }
            Assert.That(_rtc.ReadByte(At(0x0)) & 0x0F, Is.EqualTo(5), "clock output select");
            Assert.That(_rtc.ReadByte(At(0xA)) & 0x0F, Is.EqualTo(1), "24-hour system");
        }

        /// <summary>
        /// "12/24 select register": D0 = 0 is the 12-hour system, with D1 of the 10-hour digit 1 for p.m.
        /// 14:35 is 2 p.m.
        /// </summary>
        [Test]
        public void TwelveHourSystem_HasThePmBitInTheTensDigit()
        {
            _rtc.WriteByte(At(0xD), 0x09);
            _rtc.WriteByte(At(0xA), 0x00);
            _rtc.WriteByte(At(0xD), 0x08);
            Assert.That(_rtc.ReadByte(At(0x4)), Is.EqualTo(2));
            Assert.That(_rtc.ReadByte(At(0x5)), Is.EqualTo(2), "p.m., no ten");
        }

        /// <summary>
        /// Leap year counter: 0 is a leap year, and it counts 0, 1, 2, 3, 0 "in the same timing as the year
        /// counter".
        /// </summary>
        [Test]
        public void LeapYearCounter_GoesOnWithTheYear()
        {
            DateTime now = Fixed;
            AtariMegaStRtc rtc = new AtariMegaStRtc(() => now, "TestRTC");
            rtc.WriteByte(At(0xD), 0x09);
            Assert.That(rtc.ReadByte(At(0xB)) & 0x0F, Is.EqualTo(2), "2026 is two years after a leap year");

            rtc.WriteByte(At(0xB), 0x03);
            Assert.That(rtc.ReadByte(At(0xB)) & 0x0F, Is.EqualTo(3));
            now = now.AddYears(1);
            Assert.That(rtc.ReadByte(At(0xB)) & 0x0F, Is.EqualTo(0));
        }

        /// <summary>
        /// The chip has no reset pin (data sheet, "Pin configuration"): a machine reset leaves its registers.
        /// </summary>
        [Test]
        public void MachineReset_LeavesTheRegisters()
        {
            _rtc.WriteByte(At(0xD), 0x09);
            _rtc.WriteByte(At(0x4), 0x07);
            _rtc.Reset();
            Assert.That(_rtc.ReadByte(At(0xD)) & 0x0F, Is.EqualTo(9));
            Assert.That(_rtc.ReadByte(At(0x4)) & 0x0F, Is.EqualTo(7));
        }
    }
}
