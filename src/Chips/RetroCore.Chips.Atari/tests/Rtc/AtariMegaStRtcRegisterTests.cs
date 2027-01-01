//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Atari.Rtc;

namespace RetroCore.Chips.Atari.Tests.Rtc
{
    /// <summary>
    /// The registers of the Mega ST clock chip, both banks: the time digits for every second of a day
    /// and every day of a hundred years, the mode register, the alarm minutes, and the bytes around
    /// them.
    /// </summary>
    /// <remarks>
    /// Source: Ricoh RP/RF/RJ5C15 data sheet EK-086-9908, "Address mapping". The chip has four data
    /// lines, D0 to D3; a digit is one register. Register n is the byte at $FFFC21 + 2n. What the four
    /// upper data lines, the even bytes and the two write-only registers read as is not in the data
    /// sheet: those tests say so.
    /// </remarks>
    [TestFixture]
    public class AtariMegaStRtcRegisterTests
    {
        private const uint FirstRegister = 0xFFFC21;
        private const int Seconds = 0x0;
        private const int Seconds10 = 0x1;
        private const int Minutes = 0x2;
        private const int Minutes10 = 0x3;
        private const int Hours = 0x4;
        private const int Hours10 = 0x5;
        private const int DayOfWeekDigit = 0x6;
        private const int Days = 0x7;
        private const int Days10 = 0x8;
        private const int Months = 0x9;
        private const int Months10 = 0xA;
        private const int Years = 0xB;
        private const int Years10 = 0xC;
        private const int Mode = 0xD;
        private const int Test = 0xE;
        private const int ResetControl = 0xF;
        private const byte Bank1 = 0x01;

        private DateTime _now;
        private AtariMegaStRtc _rtc = null!;

        [SetUp]
        public void SetUp()
        {
            _now = new DateTime(2024, 2, 29, 23, 59, 58);
            _rtc = new AtariMegaStRtc(() => _now, "TestRTC");
            _rtc.Reset();
        }

        private static uint Address(int register)
        {
            return FirstRegister + ((uint)register * 2);
        }

        /// <summary>
        /// The digit on the four data lines of the chip.
        /// </summary>
        private int Digit(int register)
        {
            return _rtc.ReadByte(Address(register)) & 0x0F;
        }

        private void Write(int register, int value)
        {
            _rtc.WriteByte(Address(register), (byte)value);
        }

        private int Number(int register, int register10)
        {
            return (Digit(register10) * 10) + Digit(register);
        }

        // ---- Bank 0: the time --------------------------------------------------------------

        /// <summary>
        /// Registers 0 to 5 hold the time as decimal digits: every second of a day, on the 24-hour
        /// clock.
        /// </summary>
        [Test]
        public void TimeDigits_EverySecondOfADay()
        {
            DateTime midnight = new DateTime(2025, 7, 9);
            for (int second = 0; second < 86400; second++)
            {
                _now = midnight.AddSeconds(second);
                int got = (Number(Hours, Hours10) * 3600) + (Number(Minutes, Minutes10) * 60) + Number(Seconds, Seconds10);
                if (got != second || Digit(Seconds) > 9 || Digit(Minutes) > 9 || Digit(Hours) > 9 || Digit(Seconds10) > 5 || Digit(Minutes10) > 5)
                {
                    Assert.Fail("second " + second + " of the day reads as " + Number(Hours, Hours10) + ":" + Number(Minutes, Minutes10) + ":" + Number(Seconds, Seconds10));
                }
            }
        }

        /// <summary>
        /// Registers 6 to C hold the date: every day of a hundred years, with the 29th of February in
        /// the leap years. The day of the week counts one up each day and goes back to 0 after 6.
        /// </summary>
        /// <remarks>
        /// The data sheet gives the registers and that the day of the week is a counter of three bits.
        /// That 0 is Sunday, and that the year is counted from 1980 (the first year of the Atari's own
        /// calendar), is what RetroCore does; no document was found.
        /// </remarks>
        [Test]
        public void DateDigits_EveryDayOfAHundredYears()
        {
            DateTime day = new DateTime(1980, 1, 1);
            int lastWeekday = -1;
            int leapDays = 0;
            while (day.Year < 2080)
            {
                _now = day;
                int weekday = Digit(DayOfWeekDigit);
                bool isRight = Number(Days, Days10) == day.Day && Number(Months, Months10) == day.Month
                    && Number(Years, Years10) == day.Year - 1980 && weekday == (int)day.DayOfWeek
                    && Digit(Days) <= 9 && Digit(Months) <= 9 && Digit(Years) <= 9;
                if (!isRight || (lastWeekday >= 0 && weekday != (lastWeekday + 1) % 7))
                {
                    Assert.Fail("the day " + day.ToString("yyyy-MM-dd") + " reads as year " + Number(Years, Years10) + " month "
                        + Number(Months, Months10) + " day " + Number(Days, Days10) + " weekday " + weekday);
                }

                if (Number(Months, Months10) == 2 && Number(Days, Days10) == 29)
                {
                    leapDays++;
                }

                lastWeekday = weekday;
                day = day.AddDays(1);
            }

            Assert.That(leapDays, Is.EqualTo(25), "leap days from 1980 to 2079");
        }

        /// <summary>
        /// The registers follow the host's clock from one read to the next: the last second of a leap
        /// day, then the first of March.
        /// </summary>
        [Test]
        public void TimeRunsOverTheEndOfALeapDay()
        {
            Assert.That(Number(Months, Months10), Is.EqualTo(2), "month before");
            Assert.That(Number(Days, Days10), Is.EqualTo(29), "day before");
            Assert.That(Number(Hours, Hours10), Is.EqualTo(23), "hour before");
            Assert.That(Number(Seconds, Seconds10), Is.EqualTo(58), "second before");
            _now = _now.AddSeconds(2);
            Assert.That(Number(Months, Months10), Is.EqualTo(3), "month after");
            Assert.That(Number(Days, Days10), Is.EqualTo(1), "day after");
            Assert.That(Number(Hours, Hours10), Is.EqualTo(0), "hour after");
            Assert.That(Number(Seconds, Seconds10), Is.EqualTo(0), "second after");
        }

        // ---- Mode register -----------------------------------------------------------------

        /// <summary>
        /// The mode register keeps timer enable (D3), alarm enable (D2) and the bank bit (D0), and
        /// reads the same in both banks.
        /// </summary>
        [Test]
        public void ModeRegister_KeepsItsThreeBits([Values(0x0, 0x1, 0x4, 0x5, 0x8, 0x9, 0xC, 0xD)] int value)
        {
            Write(Mode, value);
            Assert.That(Digit(Mode), Is.EqualTo(value));
            Write(Mode, 0x00);
            Assert.That(Digit(Mode), Is.EqualTo(0), "and can be cleared again");
        }

        /// <summary>
        /// Only D0 chooses the bank: with it clear the minute registers show the time, whatever the
        /// other mode bits and the upper four data lines are.
        /// </summary>
        [Test]
        public void ModeRegister_OnlyBit0ChoosesTheBank()
        {
            Write(Mode, Bank1);
            Write(Minutes, 0x3);
            Write(Minutes10, 0x2);
            for (int value = 0; value < 256; value++)
            {
                Write(Mode, value);
                bool isBank1 = (value & 1) != 0;
                Assert.That(Digit(Minutes), Is.EqualTo(isBank1 ? 3 : 9), "minutes with mode $" + value.ToString("X2"));
                Assert.That(Digit(Minutes10), Is.EqualTo(isBank1 ? 2 : 5), "ten minutes with mode $" + value.ToString("X2"));
            }
        }

        /// <summary>
        /// A reset of the computer changes no register: the chip has no reset pin and runs on a battery
        /// (data sheet, "Pin configuration").
        /// </summary>
        [Test]
        public void Reset_LeavesTheRegistersAsTheyAre()
        {
            Write(Mode, Bank1);
            Write(Minutes, 0x7);
            Write(Minutes10, 0x4);
            _rtc.Reset();
            Assert.That(Digit(Mode), Is.EqualTo(Bank1), "mode");
            Assert.That(Digit(Minutes), Is.EqualTo(7), "alarm minute");
            Assert.That(Digit(Minutes10), Is.EqualTo(4), "alarm ten minutes");
        }

        // ---- Bank 1: the alarm minutes -----------------------------------------------------

        // ---- What the data sheet does not say ----------------------------------------------

        /// <summary>
        /// The even bytes of the window read $FF and take no writes, in both banks.
        /// </summary>
        /// <remarks>
        /// This is what RetroCore does; no document was found.
        /// </remarks>
        [Test]
        public void EvenBytes_AreNotTheChip([Values(0, 1)] int bank)
        {
            Write(Mode, bank);
            byte[] before = new byte[16];
            for (int register = 0; register < 16; register++)
            {
                before[register] = _rtc.ReadByte(Address(register));
            }

            for (uint address = FirstRegister + 1; address <= 0xFFFC3F; address += 2)
            {
                _rtc.WriteByte(address, 0x01);
                _rtc.WriteByte(address, 0x00);
                Assert.That(_rtc.ReadByte(address), Is.EqualTo((byte)0xFF), "byte " + address.ToString("X6"));
            }

            for (int register = 0; register < 16; register++)
            {
                Assert.That(_rtc.ReadByte(Address(register)), Is.EqualTo(before[register]), "register " + register.ToString("X"));
            }
        }

        /// <summary>
        /// The test register and the reset register can only be written (data sheet, "Addresses Eh to
        /// Fh are applicable only for Write"). Writes there do not disturb the time.
        /// </summary>
        /// <remarks>
        /// That they read $FF is what RetroCore does; no document was found.
        /// </remarks>
        [Test]
        public void TestAndResetRegister_AreWriteOnly([Values(Test, ResetControl)] int register, [Values(0, 1)] int bank)
        {
            Write(Mode, bank);
            for (int value = 0; value < 16; value += 2) // D0 of the reset register clears the alarm
            {
                Write(register, value);
                Assert.That(_rtc.ReadByte(Address(register)), Is.EqualTo((byte)0xFF));
            }

            Write(Mode, 0);
            Assert.That(Number(Hours, Hours10), Is.EqualTo(23), "hours");
            Assert.That(Number(Seconds, Seconds10), Is.EqualTo(58), "seconds");
        }

        /// <summary>
        /// A debugger's look gives what a read gives, for every byte of the window in both banks, and is
        /// not counted as a read.
        /// </summary>
        [Test]
        public void Peek_GivesWhatAReadGives([Values(0, 1)] int bank)
        {
            Write(Mode, bank);
            for (uint address = FirstRegister; address <= 0xFFFC3F; address++)
            {
                long reads = _rtc.RegisterReadCount;
                byte peeked = _rtc.PeekByte(address);
                Assert.That(_rtc.RegisterReadCount, Is.EqualTo(reads), "a look is not counted");
                Assert.That(_rtc.ReadByte(address), Is.EqualTo(peeked), "byte " + address.ToString("X6"));
            }
        }
    }
}
