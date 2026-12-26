//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Chips.Mostek.Tests
{
    /// <summary>
    /// The MK48Txx counter chain counts the seconds the scheduler gives it, not host time, and
    /// does what the ST M48T02/M48T12 datasheet (July 2000) says: the clock bytes are updated
    /// once a second (p.3), READ and WRITE halt the updates (p.9), clearing WRITE loads the
    /// counters (p.9), the STOP bit stops the oscillator (p.10), and month lengths are corrected
    /// (p.2).
    /// </summary>
    [TestFixture]
    public class Mostek48TxxCountingTests
    {
        private const uint Ctrl = 0x7F8;
        private const uint Sec = 0x7F9;
        private const uint Min = 0x7FA;
        private const uint Hour = 0x7FB;
        private const uint Day = 0x7FC;
        private const uint Date = 0x7FD;
        private const uint Month = 0x7FE;
        private const uint Year = 0x7FF;

        [Test]
        public void WithoutClockCalls_TheTimeDoesNotMove()
        {
            Mostek48T02 rtc = Set(0x10, 0x20, 0x08, 3, 0x14, 0x05, 0x58);

            for (int i = 0; i < 1000; i++)
            {
                rtc.Read(Sec);
            }

            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x10), "reading is not time passing");
        }

        [Test]
        public void EachSecond_CountsOne_AndCarriesInBcd()
        {
            Mostek48T02 rtc = Set(0x58, 0x09, 0x08, 3, 0x14, 0x05, 0x58);

            Seconds(rtc, 1);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x59));
            Seconds(rtc, 1);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(Min), Is.EqualTo((byte)0x10), "9 minutes to 10 in BCD");
        }

        [Test]
        public void ACallForSeveralSeconds_CountsThemAll()
        {
            Mostek48T02 rtc = Set(0x00, 0x00, 0x08, 3, 0x14, 0x05, 0x58);

            rtc.Clock(new SchedulerTick(0, 0, 125));

            Assert.That(rtc.Read(Min), Is.EqualTo((byte)0x02));
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x05));
        }

        [Test]
        public void Midnight_MovesTheDayAndDate_SaturdayToSunday()
        {
            Mostek48T02 rtc = Set(0x59, 0x59, 0x23, 7, 0x14, 0x05, 0x58);

            Seconds(rtc, 1);

            Assert.That(rtc.Read(Hour), Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(Day), Is.EqualTo((byte)1));
            Assert.That(rtc.Read(Date), Is.EqualTo((byte)0x15));
        }

        [TestCase((byte)0x04, (byte)0x30, (byte)0x58)]
        [TestCase((byte)0x01, (byte)0x31, (byte)0x58)]
        [TestCase((byte)0x02, (byte)0x28, (byte)0x58)]
        [TestCase((byte)0x02, (byte)0x29, (byte)0x56)]
        public void LastDateOfTheMonth_RollsToTheFirstOfTheNext(byte month, byte lastDate, byte year)
        {
            Mostek48T02 rtc = Set(0x59, 0x59, 0x23, 2, lastDate, month, year);

            Seconds(rtc, 1);

            Assert.That(rtc.Read(Date), Is.EqualTo((byte)0x01));
            Assert.That(rtc.Read(Month), Is.EqualTo((byte)(month + 1)));
        }

        [Test]
        public void February28_InALeapYear_GoesTo29()
        {
            // Year register 0x56 = 56, divisible by 4.
            Mostek48T02 rtc = Set(0x59, 0x59, 0x23, 2, 0x28, 0x02, 0x56);

            Seconds(rtc, 1);

            Assert.That(rtc.Read(Date), Is.EqualTo((byte)0x29));
            Assert.That(rtc.Read(Month), Is.EqualTo((byte)0x02));
        }

        [Test]
        public void EndOfYear99_RollsTo00()
        {
            Mostek48T02 rtc = Set(0x59, 0x59, 0x23, 5, 0x31, 0x12, 0x99);

            Seconds(rtc, 1);

            Assert.That(rtc.Read(Year), Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(Month), Is.EqualTo((byte)0x01));
            Assert.That(rtc.Read(Date), Is.EqualTo((byte)0x01));
        }

        [Test]
        public void Read_HaltsTheUpdates_WhileTheCountGoesOn()
        {
            Mostek48T02 rtc = Set(0x10, 0x00, 0x08, 3, 0x14, 0x05, 0x58);

            rtc.Write(Ctrl, 0x40);   // READ
            Seconds(rtc, 3);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x10), "the halt holds the count at the moment it was issued");

            rtc.Write(Ctrl, 0x00);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x10), "updating resumes within a second, not at once");
            Seconds(rtc, 1);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x14), "the counters went on through the halt");
        }

        [Test]
        public void HaltStart_LoadsTheCountOfThatMoment()
        {
            Mostek48T02 rtc = Set(0x10, 0x00, 0x08, 3, 0x14, 0x05, 0x58);
            rtc.NvramData[Sec] = 0x33;   // a cell changed behind the chip

            rtc.Write(Ctrl, 0x40);

            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x10));
        }

        [Test]
        public void StopBit_StopsTheCount_AndClearingItStartsItAgain()
        {
            Mostek48T02 rtc = Set(0x10 | 0x80, 0x00, 0x08, 3, 0x14, 0x05, 0x58);

            Seconds(rtc, 5);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x90), "stopped: the seconds stay, with the STOP bit");

            rtc.Write(Ctrl, 0x80);
            rtc.Write(Sec, 0x10);
            rtc.Write(Ctrl, 0x00);
            Seconds(rtc, 5);
            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x15));
        }

        [Test]
        public void FrequencyTestBit_StaysInTheDayRegister_AndTheDayCountsWithoutIt()
        {
            Mostek48T02 rtc = Set(0x59, 0x59, 0x23, 3 | 0x40, 0x14, 0x05, 0x58);

            Seconds(rtc, 1);

            Assert.That(rtc.Read(Day), Is.EqualTo((byte)(4 | 0x40)));
        }

        // The oscillator start procedure of the 1987 Thomson Memory Data Book (MK48T02, p. 1-11),
        // as the SPARCstation LX boot PROM writes it: the KS bit (hours MSB) is not an hour.
        [Test]
        public void KickStartBit_IsNotPartOfTheHour()
        {
            Mostek48T02 rtc = Set(0x10, 0x20, 0x23, 3, 0x14, 0x05, 0x58);

            rtc.Write(Ctrl, 0x80);
            rtc.Write(Sec, 0x00);
            rtc.Write(Hour, (byte)(0x23 | 0x80));
            rtc.Write(Ctrl, 0x00);
            Seconds(rtc, 3600);

            Assert.That(rtc.Read(Hour), Is.EqualTo((byte)(0x00 | 0x80)), "23 h rolls to 00 h with KS still set");
            Assert.That(rtc.Read(Date), Is.EqualTo((byte)0x15), "the hour count reached 24 and moved the date");

            rtc.Write(Ctrl, 0x80);
            rtc.Write(Hour, 0x07);
            rtc.Write(Ctrl, 0x00);
            Seconds(rtc, 1);
            Assert.That(rtc.Read(Hour), Is.EqualTo((byte)0x07), "KS cleared");
        }

        [Test]
        public void Reset_LeavesTheTime()
        {
            Mostek48T02 rtc = Set(0x10, 0x20, 0x08, 3, 0x14, 0x05, 0x58);

            rtc.Reset();

            Assert.That(rtc.Read(Sec), Is.EqualTo((byte)0x10), "the clock runs from its battery");
            Assert.That(rtc.Read(Min), Is.EqualTo((byte)0x20));
        }

        [Test]
        public void MK48T08_CountsTheSameWay_AtItsOwnClockWindow()
        {
            Mostek48T08 rtc = new Mostek48T08();
            rtc.Write(0x1FF8, 0x80);
            rtc.Write(0x1FF9, 0x59);
            rtc.Write(0x1FFA, 0x59);
            rtc.Write(0x1FFB, 0x23);
            rtc.Write(0x1FF8, 0x00);

            Seconds(rtc, 1);

            Assert.That(rtc.Read(0x1FF9), Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(0x1FFA), Is.EqualTo((byte)0x00));
            Assert.That(rtc.Read(0x1FFB), Is.EqualTo((byte)0x00));
        }

        // Sets the clock as a guest does: WRITE, the seven time bytes, WRITE cleared.
        private static Mostek48T02 Set(int sec, byte min, byte hour, int day, byte date, byte month, byte year)
        {
            Mostek48T02 rtc = new Mostek48T02();
            rtc.Write(Ctrl, 0x80);
            rtc.Write(Sec, (byte)sec);
            rtc.Write(Min, min);
            rtc.Write(Hour, hour);
            rtc.Write(Day, (byte)day);
            rtc.Write(Date, date);
            rtc.Write(Month, month);
            rtc.Write(Year, year);
            rtc.Write(Ctrl, 0x00);
            return rtc;
        }

        private static void Seconds(Mostek48T02 rtc, int count)
        {
            for (int i = 0; i < count; i++)
            {
                rtc.Clock(new SchedulerTick(0, 0));
            }
        }
    }
}
