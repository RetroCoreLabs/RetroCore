//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Atari.Rtc;
using NUnit.Framework;

namespace RetroCore.Chips.Atari.Tests.Rtc
{
    /// <summary>
    /// Tests for the Mega ST RP5C15 clock: the digits of the time and date, the two banks, setting the clock,
    /// stopping it, and the lines of the bus nothing drives.
    /// </summary>
    /// <remarks>
    /// "Ricoh" in the comments is the RP/RF/RJ5C15 data sheet EK-086. Its data bus has the four lines D0-D3 (pages 1
    /// and 2), which the Mega ST has on D0-D3 of the 68000 (drawing C100166, sheet 3); the four lines above them read 1.
    /// </remarks>
    [TestFixture]
    public class AtariMegaStRtcTests
    {
        // Fixed reference instant: 2026-06-16 14:35:42, a Tuesday.
        private static readonly DateTime Fixed = new DateTime(2026, 6, 16, 14, 35, 42, DateTimeKind.Local);

        private AtariMegaStRtc _rtc = null!;
        private DateTime _hostTime;

        [SetUp]
        public void SetUp()
        {
            _hostTime = Fixed;
            _rtc = new AtariMegaStRtc(() => _hostTime, "TestRTC");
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
            Assert.That(_rtc.ReadByte(0xFFFC21), Is.EqualTo(0xF2), "seconds units");
            Assert.That(_rtc.ReadByte(0xFFFC23), Is.EqualTo(0xF4), "seconds tens");
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(0xF5), "minutes units");
            Assert.That(_rtc.ReadByte(0xFFFC27), Is.EqualTo(0xF3), "minutes tens");
            Assert.That(_rtc.ReadByte(0xFFFC29), Is.EqualTo(0xF4), "hours units");
            Assert.That(_rtc.ReadByte(0xFFFC2B), Is.EqualTo(0xF1), "hours tens");
        }

        [Test]
        public void DateDigits_DecodeAsBcd()
        {
            // 2026-06-16 → day 16, month 06, year (since 1980) = 46.
            Assert.That(_rtc.ReadByte(0xFFFC2F), Is.EqualTo(0xF6), "day units");
            Assert.That(_rtc.ReadByte(0xFFFC31), Is.EqualTo(0xF1), "day tens");
            Assert.That(_rtc.ReadByte(0xFFFC33), Is.EqualTo(0xF6), "month units");
            Assert.That(_rtc.ReadByte(0xFFFC35), Is.EqualTo(0xF0), "month tens");
            Assert.That(_rtc.ReadByte(0xFFFC37), Is.EqualTo(0xF6), "year units (2026-1980=46)");
            Assert.That(_rtc.ReadByte(0xFFFC39), Is.EqualTo(0xF4), "year tens (2026-1980=46)");
        }

        [Test]
        public void Weekday_IsZeroBasedSunday()
        {
            // 2026-06-16 is a Tuesday → 2.
            Assert.That(_rtc.ReadByte(0xFFFC2D), Is.EqualTo(0xF0 | (int)DayOfWeek.Tuesday));
            Assert.That(_rtc.ReadByte(0xFFFC2D), Is.EqualTo(0xF2));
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
        public void Bank1_AlarmMinutes_KeepTheBitsTheChipHas()
        {
            _rtc.WriteByte(0xFFFC3B, 0x09);   // timer on, bank 1
            _rtc.WriteByte(0xFFFC25, 0x0A);
            _rtc.WriteByte(0xFFFC27, 0x0B);
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(0xFA), "1-minute alarm register: four bits");

            // The 10-minute alarm register has no D3: "always 0 for Read" (Ricoh page 6).
            Assert.That(_rtc.ReadByte(0xFFFC27), Is.EqualTo(0xF3), "10-minute alarm register: three bits");

            _rtc.WriteByte(0xFFFC3B, 0x08);
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(0xF5), "the minutes of the time are untouched");

            _rtc.WriteByte(0xFFFC3F, 0x0D);   // bit 0: "Resets all alarm registers" (page 7)
            _rtc.WriteByte(0xFFFC3B, 0x09);
            Assert.That(_rtc.ReadByte(0xFFFC25), Is.EqualTo(0xF0));
        }

        [Test]
        public void Bank0_WrittenDigits_SetTheClock_AndItRunsOnFromThere()
        {
            // "BANK0: Setting and reading of time" (Ricoh page 7).
            Set(1999, 12, 31, 23, 59, 58);
            Assert.That(Digits(), Is.EqualTo("19-12-31 23:59:58"));

            _hostTime = _hostTime.AddSeconds(1);
            Assert.That(Digits(), Is.EqualTo("19-12-31 23:59:59"));

            _hostTime = _hostTime.AddSeconds(1);
            Assert.That(Digits(), Is.EqualTo("20-01-01 00:00:00"));
        }

        [Test]
        public void Weekday_IsACounterOfItsOwn()
        {
            _rtc.WriteByte(0xFFFC2D, 6);
            Assert.That(_rtc.ReadByte(0xFFFC2D), Is.EqualTo(0xF6));
            _hostTime = _hostTime.AddDays(1);
            Assert.That(_rtc.ReadByte(0xFFFC2D), Is.EqualTo(0xF0), "after 6 comes 0");
        }

        [Test]
        public void TimerOff_StopsTheClock_AndMakesUpForOneSecondAtMost()
        {
            // Mode bit 3 at 0 stops the seconds; a carry in that time is held until it is 1 again (Ricoh page 7).
            _rtc.WriteByte(0xFFFC3B, 0x00);
            _hostTime = _hostTime.AddSeconds(20);
            Assert.That(Digits(), Is.EqualTo("46-06-16 14:35:42"));

            _rtc.WriteByte(0xFFFC3B, 0x08);
            Assert.That(Digits(), Is.EqualTo("46-06-16 14:35:43"));
            _hostTime = _hostTime.AddSeconds(1);
            Assert.That(Digits(), Is.EqualTo("46-06-16 14:35:44"));
        }

        [TestCase(29, "46-06-16 14:35:00")]
        [TestCase(30, "46-06-16 14:36:00")]
        public void Adjust_GoesToTheNearestMinute(int second, string expected)
        {
            // Ricoh page 7, ADJ: 00 to 29 back to 00, 30 to 59 on to the next minute.
            Set(2026, 6, 16, 14, 35, second);
            _rtc.WriteByte(0xFFFC3B, 0x09);
            _rtc.WriteByte(0xFFFC23, 0x01);
            _rtc.WriteByte(0xFFFC3B, 0x08);
            Assert.That(Digits(), Is.EqualTo(expected));
        }

        [Test]
        public void TwelveHourClock_HasTheAfternoonInBit1OfTheTens()
        {
            // Ricoh page 7: address A of bank 1, D0 = 0 for 12 hours; "10-hour counter as D1=1 for p.m.".
            _rtc.WriteByte(0xFFFC3B, 0x09);
            _rtc.WriteByte(0xFFFC35, 0x00);
            _rtc.WriteByte(0xFFFC3B, 0x08);
            Assert.That(_rtc.ReadByte(0xFFFC29), Is.EqualTo(0xF2), "2 p.m.");
            Assert.That(_rtc.ReadByte(0xFFFC2B), Is.EqualTo(0xF2), "p.m., no ten");

            _rtc.WriteByte(0xFFFC29, 1);
            _rtc.WriteByte(0xFFFC2B, 3);    // 11 p.m.
            _rtc.WriteByte(0xFFFC3B, 0x09);
            _rtc.WriteByte(0xFFFC35, 0x01);
            _rtc.WriteByte(0xFFFC3B, 0x08);
            Assert.That(Digits(), Is.EqualTo("46-06-16 23:35:42"));
        }

        [TestCase(0, "20-02-29")]
        [TestCase(1, "20-03-01")]
        public void LeapYearCounter_DecidesHowLongFebruaryIs(int counter, string expected)
        {
            // Ricoh page 7: address B of bank 1, 0 in a leap year.
            Set(2000, 2, 28, 23, 59, 59);
            _rtc.WriteByte(0xFFFC3B, 0x09);
            _rtc.WriteByte(0xFFFC37, (byte)counter);
            Assert.That(_rtc.ReadByte(0xFFFC37), Is.EqualTo(0xF0 | counter));
            _rtc.WriteByte(0xFFFC3B, 0x08);
            _hostTime = _hostTime.AddSeconds(1);
            Assert.That(Digits(), Does.StartWith(expected));
        }

        [Test]
        public void MachineReset_LeavesTheClockAlone()
        {
            // The chip has no reset pin (Ricoh page 2).
            Set(1990, 5, 6, 7, 8, 9);
            _rtc.WriteByte(0xFFFC3B, 0x09);
            _rtc.Reset();
            Assert.That(_rtc.ReadByte(0xFFFC3B), Is.EqualTo(0xF9));
            _rtc.WriteByte(0xFFFC3B, 0x08);
            Assert.That(Digits(), Is.EqualTo("10-05-06 07:08:09"));
        }

        [Test]
        public void TestAndResetRegister_CannotBeRead()
        {
            // "Addresses Eh to Fh are applicable only for Write" (Ricoh page 7).
            _rtc.WriteByte(0xFFFC3D, 0x00);
            _rtc.WriteByte(0xFFFC3F, 0x0C);
            Assert.That(_rtc.ReadByte(0xFFFC3D), Is.EqualTo(0xFF));
            Assert.That(_rtc.ReadByte(0xFFFC3F), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// The chip tools show the sixteen registers by name, and a look is not a read of the program.
        /// </summary>
        [Test]
        public void RegisterMap_NamesTheSixteenRegisters_AndALookIsNoRead()
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(_rtc);
            Assert.That(registers, Has.Length.EqualTo(16));
            Assert.That(ChipRegisterInspection.TryResolveRegister(_rtc, nameof(AtariMegaStRtcRegister.Mode), out ChipRegisterDescriptor? mode), Is.True);
            Assert.That(ChipRegisterInspection.ReadRegister(_rtc, mode!, 0, live: false), Is.EqualTo(0xF8), "timer on, bank 0");
            Assert.That(_rtc.RegisterReadCount, Is.Zero);
        }

        private void Set(int year, int month, int day, int hour, int minute, int second)
        {
            _rtc.WriteByte(0xFFFC3B, 0x09);
            _rtc.WriteByte(0xFFFC37, (byte)(year & 3));
            _rtc.WriteByte(0xFFFC3B, 0x08);
            int[] numbers = { second, minute, hour, day, month, year - 1980 };
            uint[] units = { 0xFFFC21, 0xFFFC25, 0xFFFC29, 0xFFFC2F, 0xFFFC33, 0xFFFC37 };
            for (int i = 0; i < numbers.Length; i++)
            {
                _rtc.WriteByte(units[i], (byte)(numbers[i] % 10));
                _rtc.WriteByte(units[i] + 2, (byte)(numbers[i] / 10));
            }
        }

        private string Digits()
        {
            uint[] places = { 0xFFFC39, 0xFFFC35, 0xFFFC31, 0xFFFC2B, 0xFFFC27, 0xFFFC23 };
            string text = "";
            for (int i = 0; i < places.Length; i++)
            {
                text += (char)('0' + (_rtc.PeekByte(places[i]) & 0x0F));
                text += (char)('0' + (_rtc.PeekByte(places[i] - 2) & 0x0F));
                if (i < 5) text += "-- ::"[i];
            }

            return text;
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
