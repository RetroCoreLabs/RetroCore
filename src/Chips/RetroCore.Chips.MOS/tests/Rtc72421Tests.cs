//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.MOS.Rtc.RTC72421;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The Epson RTC-72421 clock chip against its Application Manual (Seiko Epson MQ162-01):
    /// the register table of page 9, the 12-hour and 24-hour forms of the hour digits
    /// (page 11), HOLD and BUSY (page 12), the 30-second adjust (page 13), STOP and RESET
    /// (page 10). The time comes from a clock the test moves by hand.
    /// </summary>
    [TestFixture]
    public class Rtc72421Tests
    {
        // A clock the test sets: the chip must show this and nothing of the host's clock.
        private sealed class HandClock
        {
            public DateTime Now;

            public HandClock(DateTime start)
            {
                Now = start;
            }

            public DateTime Read()
            {
                return Now;
            }
        }

        // Saturday 26 December 2026, 17:48:39.250.
        private static readonly DateTime s_start = new DateTime(2026, 12, 26, 17, 48, 39, 250);

        private static RTC72421 NewChip(HandClock clock)
        {
            return new RTC72421(clock.Read, "TEST-RTC");
        }

        private static int[] ReadDigits(RTC72421 rtc)
        {
            int[] digits = new int[13];
            for (int i = 0; i < digits.Length; i++)
            {
                digits[i] = rtc.Read(i);
            }
            return digits;
        }

        /// <summary>
        /// Page 9: the 13 digit registers in table order, here in the 24-hour form. Day of
        /// week uses the manual's example coding, 0 = Sunday, so Saturday is 6.
        /// </summary>
        [Test]
        public void Digits_In24HourMode_FollowTheRegisterTable()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            rtc.Write(RTC72421.RegControlF, RTC72421.Hours24Bit);

            int[] digits = ReadDigits(rtc);

            //                                S1 S10 MI1 MI10 H1 H10 D1 D10 MO1 MO10 Y1 Y10 W
            Assert.That(digits, Is.EqualTo(new[] { 9, 3, 8, 4, 7, 1, 6, 2, 2, 1, 6, 2, 6 }));
        }

        /// <summary>
        /// Page 11: with the 24/12 bit 0 the hours run 12:00 to 11:59 and H10 bit 2 is 1 for
        /// p.m. The chip starts in this form (control F = 0), which is the form the CMD HD
        /// boot ROM leaves it in. 17:48 is 5:48 p.m.: H1 = 5, H10 = 0 + PM bit.
        /// </summary>
        [Test]
        public void Digits_In12HourMode_GiveHourAndPmBit()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);

            Assert.That(rtc.Read(RTC72421.RegH1), Is.EqualTo(5));
            Assert.That(rtc.Read(RTC72421.RegH10), Is.EqualTo(RTC72421.PmBit));

            // Midnight is 12 a.m., noon is 12 p.m.
            clock.Now = new DateTime(2026, 12, 26, 0, 5, 0);
            Assert.That(rtc.Read(RTC72421.RegH1), Is.EqualTo(2));
            Assert.That(rtc.Read(RTC72421.RegH10), Is.EqualTo(1));
            clock.Now = new DateTime(2026, 12, 26, 12, 5, 0);
            Assert.That(rtc.Read(RTC72421.RegH1), Is.EqualTo(2));
            Assert.That(rtc.Read(RTC72421.RegH10), Is.EqualTo(1 | RTC72421.PmBit));
        }

        /// <summary>
        /// Page 12: BUSY is always 1 while HOLD is 0; with HOLD = 1 and no count step going
        /// on it is 0. HOLD reads back as written.
        /// </summary>
        [Test]
        public void Busy_IsOneWithoutHold_AndZeroUnderHold()
        {
            RTC72421 rtc = NewChip(new HandClock(s_start));

            Assert.That(rtc.Read(RTC72421.RegControlD), Is.EqualTo(RTC72421.BusyBit));

            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);
            Assert.That(rtc.Read(RTC72421.RegControlD), Is.EqualTo(RTC72421.HoldBit));

            rtc.Write(RTC72421.RegControlD, 0);
            Assert.That(rtc.Read(RTC72421.RegControlD), Is.EqualTo(RTC72421.BusyBit));
        }

        /// <summary>
        /// Page 12: while HOLD is 1 the digits stand still, so all of them are of one moment;
        /// when HOLD goes back to 0 the count has moved on.
        /// </summary>
        [Test]
        public void Hold_FreezesTheDigits_UntilReleased()
        {
            HandClock clock = new HandClock(new DateTime(2026, 12, 26, 17, 48, 59));
            RTC72421 rtc = NewChip(clock);

            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);
            clock.Now = clock.Now.AddSeconds(1);

            Assert.That(rtc.Read(RTC72421.RegS1), Is.EqualTo(9), "seconds under HOLD");
            Assert.That(rtc.Read(RTC72421.RegMi1), Is.EqualTo(8), "minutes under HOLD");

            rtc.Write(RTC72421.RegControlD, 0);

            Assert.That(rtc.Read(RTC72421.RegS1), Is.EqualTo(0), "seconds after HOLD");
            Assert.That(rtc.Read(RTC72421.RegMi1), Is.EqualTo(9), "minutes after HOLD");
        }

        /// <summary>Without HOLD the digits are those of the running count.</summary>
        [Test]
        public void WithoutHold_DigitsFollowTheClock()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);

            Assert.That(rtc.Read(RTC72421.RegS1), Is.EqualTo(9));
            clock.Now = clock.Now.AddSeconds(5);
            Assert.That(rtc.Read(RTC72421.RegS1), Is.EqualTo(4));
            Assert.That(rtc.Read(RTC72421.RegS10), Is.EqualTo(4));
        }

        /// <summary>
        /// A time written under HOLD is the time the count goes on from: 5 seconds later the
        /// chip shows the written time plus 5 seconds, whatever the time source says.
        /// </summary>
        [Test]
        public void WrittenTime_IsKept_AndCountsOn()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            rtc.Write(RTC72421.RegControlF, RTC72421.Hours24Bit);

            // 1 March 1993, 08:15:30, a Monday (1).
            int[] set = { 0, 3, 5, 1, 8, 0, 1, 0, 3, 0, 3, 9, 1 };
            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);
            for (int i = 0; i < set.Length; i++)
            {
                rtc.Write(i, (byte)set[i]);
            }
            rtc.Write(RTC72421.RegControlD, 0);

            Assert.That(rtc.Now, Is.EqualTo(new DateTime(1993, 3, 1, 8, 15, 30)));

            clock.Now = clock.Now.AddSeconds(5);
            Assert.That(ReadDigits(rtc), Is.EqualTo(new[] { 5, 3, 5, 1, 8, 0, 1, 0, 3, 0, 3, 9, 1 }));
        }

        /// <summary>
        /// Page 11: the day of week is a counter of its own. A program that writes another
        /// number for today gets that coding back, and it steps with the day.
        /// </summary>
        [Test]
        public void DayOfWeek_WrittenValue_MovesTheCounter()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            Assert.That(rtc.Read(RTC72421.RegW), Is.EqualTo(6), "Saturday in the 0 = Sunday coding");

            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);
            rtc.Write(RTC72421.RegW, 0);
            rtc.Write(RTC72421.RegControlD, 0);

            Assert.That(rtc.Read(RTC72421.RegW), Is.EqualTo(0), "the written number for today");
            clock.Now = clock.Now.AddDays(1);
            Assert.That(rtc.Read(RTC72421.RegW), Is.EqualTo(1), "one more the next day");
        }

        /// <summary>
        /// Page 10: bits marked "*" in the register table read 0 and cannot be written. S10
        /// has 3 bits, D10 has 2, MO10 has 1, W has 3.
        /// </summary>
        [Test]
        public void BitsThatDoNotExist_ReadZero()
        {
            RTC72421 rtc = NewChip(new HandClock(s_start));
            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);

            rtc.Write(RTC72421.RegS10, 0xF);
            rtc.Write(RTC72421.RegD10, 0xF);
            rtc.Write(RTC72421.RegMo10, 0xF);
            rtc.Write(RTC72421.RegW, 0xF);

            Assert.That(rtc.Read(RTC72421.RegS10), Is.EqualTo(0x7));
            Assert.That(rtc.Read(RTC72421.RegD10), Is.EqualTo(0x3));
            Assert.That(rtc.Read(RTC72421.RegMo10), Is.EqualTo(0x1));
            Assert.That(rtc.Read(RTC72421.RegW), Is.EqualTo(0x7));
        }

        /// <summary>
        /// Page 13: writing 1 to the 30-s ADJ bit rounds to the nearest whole minute: 39
        /// seconds goes up to the next minute, 29 seconds goes down. The bit reads 0 after.
        /// </summary>
        [Test]
        public void Adjust30Seconds_RoundsToTheNearestMinute()
        {
            HandClock clock = new HandClock(new DateTime(2026, 12, 26, 17, 48, 39));
            RTC72421 rtc = NewChip(clock);
            rtc.Write(RTC72421.RegControlD, RTC72421.Adjust30Bit);
            Assert.That(rtc.Now, Is.EqualTo(new DateTime(2026, 12, 26, 17, 49, 0)));
            Assert.That(rtc.Read(RTC72421.RegControlD) & RTC72421.Adjust30Bit, Is.EqualTo(0));

            clock = new HandClock(new DateTime(2026, 12, 26, 17, 48, 29));
            rtc = NewChip(clock);
            rtc.Write(RTC72421.RegControlD, RTC72421.Adjust30Bit);
            Assert.That(rtc.Now, Is.EqualTo(new DateTime(2026, 12, 26, 17, 48, 0)));
        }

        /// <summary>
        /// Page 10: STOP = 1 holds the count; back at 0 it goes on from where it stood.
        /// </summary>
        [Test]
        public void Stop_HoldsTheCount_AndItGoesOnAfter()
        {
            HandClock clock = new HandClock(new DateTime(2026, 12, 26, 17, 48, 30));
            RTC72421 rtc = NewChip(clock);

            rtc.Write(RTC72421.RegControlF, RTC72421.StopBit);
            clock.Now = clock.Now.AddSeconds(20);
            Assert.That(rtc.Read(RTC72421.RegS10), Is.EqualTo(3), "stood still");
            Assert.That(rtc.Read(RTC72421.RegControlF), Is.EqualTo(RTC72421.StopBit));

            rtc.Write(RTC72421.RegControlF, 0);
            clock.Now = clock.Now.AddSeconds(5);
            Assert.That(rtc.Now, Is.EqualTo(new DateTime(2026, 12, 26, 17, 48, 35)), "went on from where it stood");
        }

        /// <summary>Page 10: RESET = 1 sets the part of the count below one second to 0.</summary>
        [Test]
        public void ResetBit_ClearsThePartBelowOneSecond()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            Assert.That(rtc.Now.Millisecond, Is.EqualTo(250));

            rtc.Write(RTC72421.RegControlF, RTC72421.ResetBit);

            Assert.That(rtc.Now, Is.EqualTo(new DateTime(2026, 12, 26, 17, 48, 39)));
        }

        /// <summary>
        /// Control E and the TEST and 24/12 bits of control F read back as written; only the
        /// low 4 bits of an address and of the data are used.
        /// </summary>
        [Test]
        public void ControlRegisters_ReadBackAsWritten()
        {
            RTC72421 rtc = NewChip(new HandClock(s_start));

            rtc.Write(RTC72421.RegControlE, 0x04);
            Assert.That(rtc.Read(RTC72421.RegControlE), Is.EqualTo(0x04));

            rtc.Write(0x10 | RTC72421.RegControlF, 0xF0 | RTC72421.Hours24Bit | RTC72421.TestBit);
            Assert.That(rtc.Read(0x20 | RTC72421.RegControlF), Is.EqualTo(RTC72421.Hours24Bit | RTC72421.TestBit));
        }

        /// <summary>
        /// Page 9 note 2 calls digits that give no real date "unpredictable". Here they are
        /// not taken: the count goes on from where it was.
        /// </summary>
        [Test]
        public void ImpossibleDate_IsNotTaken()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);

            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);
            rtc.Write(RTC72421.RegMo1, 9);   // month 19
            rtc.Write(RTC72421.RegControlD, 0);

            Assert.That(rtc.Now, Is.EqualTo(s_start));
        }

        /// <summary>
        /// The battery keeps the difference to the time source, so a set clock goes on while the power is off.
        /// </summary>
        [Test]
        public void Battery_KeepsTheTimeThatWasSet_AndTheControlBits()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            Assert.That(rtc.NvramDirty, Is.False, "a new chip");
            rtc.Write(RTC72421.RegControlF, RTC72421.Hours24Bit);
            rtc.Write(RTC72421.RegControlD, RTC72421.HoldBit);
            rtc.Write(RTC72421.RegH1, 1);
            rtc.Write(RTC72421.RegW, 3);
            rtc.Write(RTC72421.RegControlD, 0);
            rtc.Write(RTC72421.RegControlE, 0x5);
            Assert.That(rtc.NvramDirty, Is.True);
            byte[] image = rtc.GetNvramSnapshot();
            Assert.That(image, Has.Length.EqualTo(rtc.NvramSize));

            clock.Now = s_start.AddDays(2);
            RTC72421 next = NewChip(clock);
            next.LoadNvramSnapshot(image);
            Assert.That(next.NvramDirty, Is.False);
            Assert.That(next.Now, Is.EqualTo(new DateTime(2026, 12, 28, 11, 48, 39)));
            Assert.That(next.Read(RTC72421.RegW), Is.EqualTo(5));
            Assert.That(next.Read(RTC72421.RegControlF), Is.EqualTo(RTC72421.Hours24Bit));
            Assert.That(next.Read(RTC72421.RegControlE), Is.EqualTo(0x5));
        }

        /// <summary>
        /// A stopped clock stands at the same moment after the power was off.
        /// </summary>
        [Test]
        public void Battery_KeepsAStoppedClockStopped()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            rtc.Write(RTC72421.RegControlF, RTC72421.StopBit);
            byte[] image = rtc.GetNvramSnapshot();
            clock.Now = s_start.AddDays(2);
            RTC72421 next = NewChip(clock);
            next.LoadNvramSnapshot(image);
            Assert.That(next.Now, Is.EqualTo(s_start));
        }

        /// <summary>
        /// A file that is not a saved clock changes nothing.
        /// </summary>
        [Test]
        public void Battery_WrongImage_IsNotTaken()
        {
            HandClock clock = new HandClock(s_start);
            RTC72421 rtc = NewChip(clock);
            rtc.LoadNvramSnapshot(new byte[3]);
            byte[] noise = new byte[rtc.NvramSize];
            Array.Fill(noise, (byte)0x7F);
            rtc.LoadNvramSnapshot(noise);
            noise[16] = 0;
            rtc.LoadNvramSnapshot(noise);
            Assert.That(rtc.Now, Is.EqualTo(s_start));
        }

        /// <summary>
        /// Years counted from 1900: the tens digit goes past 9, and a year written so comes back the same.
        /// </summary>
        [Test]
        public void YearFrom1900_TensDigitGoesPastNine()
        {
            RTC72421 rtc = NewChip(new HandClock(s_start));
            rtc.YearFrom1900 = true;
            Assert.That(rtc.Read(RTC72421.RegY10), Is.EqualTo(12));
            Assert.That(rtc.Read(RTC72421.RegY1), Is.EqualTo(6));
            rtc.Write(RTC72421.RegY10, 10);
            Assert.That(rtc.Now.Year, Is.EqualTo(2006));
            Assert.That(rtc.Read(RTC72421.RegY10), Is.EqualTo(10));
            rtc.Write(RTC72421.RegY10, 9);
            Assert.That(rtc.Now.Year, Is.EqualTo(1996));
            Assert.That(rtc.Read(RTC72421.RegY10), Is.EqualTo(9));
        }
    }
}
