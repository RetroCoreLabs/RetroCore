//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.MOS.Rtc.RP5C01A;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The Ricoh RP5C01A against its data sheet (EK-086-9804). The time comes from a clock that the test moves by hand.
    /// </summary>
    [TestFixture]
    public class Rp5c01aTests
    {
        // Thursday 31 December 2026, 21:48:39.250.
        private static readonly DateTime s_start = new DateTime(2026, 12, 31, 21, 48, 39, 250);

        private DateTime _host;
        private RP5C01A _chip = null!;

        [SetUp]
        public void NewChip()
        {
            _host = s_start;
            _chip = new RP5C01A(() => _host);
        }

        [Test]
        public void TimePage_GivesTheDigits()
        {
            Assert.That(Page(0x8), Is.EqualTo(new byte[] { 9, 3, 8, 4, 1, 2, 4, 1, 3, 2, 1, 6, 2 }));
            _host = _host.AddSeconds(701);
            Assert.That(Page(0x8), Is.EqualTo(new byte[] { 0, 2, 0, 0, 2, 2, 4, 1, 3, 2, 1, 6, 2 }), "22:00:20");
        }

        [TestCase(0, 2, 1)]
        [TestCase(11, 1, 1)]
        [TestCase(12, 2, 3)]
        [TestCase(21, 9, 2)]
        public void TwelveHours_HaveTheirOwnDigitsAndThePmBit(int hour, int ones, int tens)
        {
            _host = new DateTime(2026, 12, 31, hour, 0, 0);
            _chip.Write(0xD, 0x9);
            _chip.Write(0xA, 0);
            byte[] digits = Page(0x8);
            Assert.That(digits[4], Is.EqualTo(ones));
            Assert.That(digits[5], Is.EqualTo(tens));
            _chip.Write(0xD, 0x0);
            _chip.Write(0, 5);
            _chip.Write(0xD, 0x8);
            Assert.That(_chip.Now.Hour, Is.EqualTo(hour), "the digits give the same hour back");
        }

        [TestCase(0.5, 0.5)]
        [TestCase(0.9, 0.9)]
        [TestCase(3.0, 1.0)]
        public void Stopped_TheDigitsStand_AndOneCarryIsKept(double seconds, double kept)
        {
            _chip.Write(0xD, 0x0);
            _host = _host.AddSeconds(seconds);
            Assert.That(_chip.Read(0), Is.EqualTo(9));
            _chip.Write(0xD, 0x8);
            Assert.That(_chip.Now, Is.EqualTo(s_start.AddSeconds(kept)));
        }

        [Test]
        public void SetByAProgram_TheClockGoesOnFromThere()
        {
            Set(5, 0, 9, 5, 3, 2, 1, 8, 2, 2, 0, 4, 9);
            _host = _host.AddSeconds(60);
            Assert.That(_chip.Now, Is.EqualTo(new DateTime(1994, 3, 1, 0, 0, 5, 250)));
            Assert.That(_chip.Read(6), Is.EqualTo(2), "the day of the week goes on from what was written");
        }

        [Test]
        public void DigitsThatAreNoDate_AreNotTaken()
        {
            Set(0, 0, 0, 0, 0, 0, 0, 1, 3, 2, 0, 6, 2);
            Assert.That(_chip.Now, Is.EqualTo(s_start));
        }

        [Test]
        public void SettingsPage_KeepsOnlyTheBitsThatExist()
        {
            _chip.Write(0xD, 0x9);
            for (int i = 0; i < 13; i++) _chip.Write(i, 0xF);
            Assert.That(Page(0x9), Is.EqualTo(new byte[] { 0, 0, 0xF, 7, 0xF, 3, 7, 0xF, 3, 0, 1, 3, 0 }));
            _chip.Write(0xF, 0x1);
            Assert.That(Page(0x9), Is.EqualTo(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 3, 0 }), "the alarm is reset");
        }

        [Test]
        public void LeapYearCounter_StepsWithTheYear_AndNotWithNewDigits()
        {
            _chip.Write(0xD, 0x9);
            _chip.Write(0xB, 3);
            _host = _host.AddDays(1);
            Assert.That(_chip.Read(0xB), Is.Zero);
            // 1994 is at another place in the four years than 2027.
            Set(0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 4, 9);
            _chip.Write(0xD, 0x9);
            Assert.That(_chip.Read(0xB), Is.Zero);
        }

        [Test]
        public void MemoryPages_AreApart_AndLiveOnTheBattery()
        {
            for (int page = 2; page < 4; page++)
            {
                _chip.Write(0xD, (byte)(8 | page));
                for (int i = 0; i < 13; i++) _chip.Write(i, (byte)(i + page));
            }
            Set(0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 5, 9);
            Assert.That(_chip.NvramDirty, Is.True);
            DateTime set = _chip.Now;
            RP5C01A other = new RP5C01A(() => _host);
            other.LoadNvramSnapshot(_chip.GetNvramSnapshot());
            _chip = other;
            Assert.That(_chip.Now, Is.EqualTo(set));
            Assert.That(Page(0xA), Is.EqualTo(new byte[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14 }));
            Assert.That(Page(0xB), Is.EqualTo(new byte[] { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }));
        }

        [Test]
        public void ModeCanBeRead_TestAndResetCannot()
        {
            _chip.Write(0xD, 0xE);
            Assert.That(_chip.Read(0xD), Is.EqualTo(0xE));
            Assert.That(_chip.Read(0xE), Is.Zero);
            Assert.That(_chip.Read(0xF), Is.Zero);
        }

        [Test]
        public void ResetOfTheDivider_TakesAwayThePartBelowTheSecond()
        {
            _chip.Write(0xF, 0x2);
            Assert.That(_chip.Now, Is.EqualTo(s_start.AddMilliseconds(-250)));
        }

        private void Set(params byte[] digits)
        {
            _chip.Write(0xD, 0x0);
            for (int i = 0; i < digits.Length; i++) _chip.Write(i, digits[i]);
            _chip.Write(0xD, 0x8);
        }

        private byte[] Page(byte mode)
        {
            _chip.Write(0xD, mode);
            byte[] digits = new byte[13];
            for (int i = 0; i < digits.Length; i++) digits[i] = _chip.Read(i);
            return digits;
        }
    }
}
