//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Intersil.Tests
{
    /// <summary>
    /// The ICM7170 as its data sheet tells it (FN3019.6, November 2003; AN9803 for the calendar). One
    /// tick is 1/100 second unless a test says otherwise.
    /// </summary>
    [TestFixture]
    public class Intersil7170DataSheetTests
    {
        private const uint Hundredths = 0;
        private const uint Hours = 1;
        private const uint Minutes = 2;
        private const uint Seconds = 3;
        private const uint Month = 4;
        private const uint Day = 5;
        private const uint Year = 6;
        private const uint Weekday = 7;
        private const uint Alarm = 8;
        private const uint Interrupt = 0x10;
        private const uint Command = 0x11;

        private const byte Running24 = 0x0C;
        private const byte Running12 = 0x08;
        private const byte Stopped24 = 0x04;
        private const byte InterruptEnable = 0x10;
        private const byte TestMode = 0x20;

        private Intersil7170 _clock = null!;
        private int _raised;

        [SetUp]
        public void SetUp()
        {
            _clock = new Intersil7170(0, 0x20, clocksPerHsec: 1);
            _raised = 0;
            _clock.OnInterrupt += asserted =>
            {
                if (asserted) _raised++;
            };
            Set(2000 - 1968, 1, 1, 6, 0, 0, 0, 0);
        }

        /// <summary>
        /// The crystal moves the time, a read does not: a thousand reads give the same hundredth.
        /// </summary>
        [Test]
        public void Reads_DoNotMoveTheTime()
        {
            byte first = _clock.Read(Hundredths);
            for (int i = 0; i < 1000; i++)
            {
                for (uint register = 0; register < 0x12; register++) _clock.Read(register);
            }

            Assert.That(_clock.Read(Hundredths), Is.EqualTo(first));
            _clock.Tick();
            Assert.That(_clock.Read(Hundredths), Is.EqualTo(first + 1));
        }

        /// <summary>
        /// The divider gives one pulse for the number of ticks the constructor was told.
        /// </summary>
        [Test]
        public void Divider_GivesOnePulse_ForItsNumberOfTicks()
        {
            Intersil7170 clock = new Intersil7170(0, 0x20, clocksPerHsec: 7);
            clock.Write(Hundredths, 0);
            for (int i = 0; i < 7 * 42 - 1; i++) clock.Tick();
            Assert.That(clock.Read(Hundredths), Is.EqualTo((byte)41));
            clock.Tick();
            Assert.That(clock.Read(Hundredths), Is.EqualTo((byte)42));
        }

        /// <summary>
        /// Table 2: bits 1 and 0 of the command name the crystal. One of 32.768 kHz with the divider for
        /// 1.048576, 2.097152 or 4.194304 MHz is 32, 64 or 128 times too slow.
        /// </summary>
        [TestCase(0, 1)]
        [TestCase(1, 32)]
        [TestCase(2, 64)]
        [TestCase(3, 128)]
        public void CrystalBits_SetTheDivider(int crystal, int ticksPerPulse)
        {
            _clock.Write(Command, (byte)(Running24 | crystal));
            _clock.Write(Hundredths, 0);
            Run(ticksPerPulse * 3);
            Assert.That(_clock.Read(Hundredths), Is.EqualTo((byte)3));
        }

        /// <summary>
        /// General note 1: a read of the hundredths holds the other counters for reading. They stay as
        /// they were until the hundredths are read again.
        /// </summary>
        [Test]
        public void ReadOfTheHundredths_LatchesTheOthers()
        {
            Set(32, 12, 31, 5, 23, 59, 59, 99);
            _clock.Read(Hundredths);
            _clock.Tick();
            byte[] before = { 23, 59, 59, 12, 31, 32, 5 };
            for (uint i = 0; i < before.Length; i++) Assert.That(_clock.Read(Hours + i), Is.EqualTo(before[i]), $"latch {i + 1}");

            Assert.That(_clock.Read(Hundredths), Is.Zero);
            byte[] after = { 0, 0, 0, 1, 1, 33, 6 };
            for (uint i = 0; i < after.Length; i++) Assert.That(_clock.Read(Hours + i), Is.EqualTo(after[i]), $"counter {i + 1}");
        }

        /// <summary>
        /// A written counter is seen after the next read of the hundredths, not before.
        /// </summary>
        [Test]
        public void WrittenCounter_IsSeen_AfterTheLatchIsFilled()
        {
            _clock.Read(Hundredths);
            _clock.Write(Minutes, 42);
            Assert.That(_clock.Read(Minutes), Is.Zero);
            _clock.Read(Hundredths);
            Assert.That(_clock.Read(Minutes), Is.EqualTo((byte)42));
        }

        /// <summary>
        /// Table 3: how many bits each counter has; the others read 0.
        /// </summary>
        [TestCase(Hours, 0x1F)]
        [TestCase(Minutes, 0x3F)]
        [TestCase(Seconds, 0x3F)]
        [TestCase(Month, 0x0F)]
        [TestCase(Day, 0x1F)]
        [TestCase(Year, 0x7F)]
        [TestCase(Weekday, 0x07)]
        public void Counter_HasOnlyItsOwnBits(uint register, int bits)
        {
            _clock.Write(register, 0xFF);
            _clock.Read(Hundredths);
            Assert.That(_clock.Read(register), Is.EqualTo((byte)bits));
        }

        /// <summary>
        /// The command register can only be written, and nothing stands behind the last one.
        /// </summary>
        [TestCase(Command)]
        [TestCase(0x12u)]
        [TestCase(0x1Fu)]
        public void NothingToRead_GivesAllOnes(uint register) => Assert.That(_clock.Read(register), Is.EqualTo((byte)0xFF));

        /// <summary>
        /// Table 2, bit 3: a stopped clock stands still, interrupts and all.
        /// </summary>
        [Test]
        public void StopBit_StopsTheCounters()
        {
            _clock.Write(Command, Stopped24);
            Run(500);
            Assert.That(_clock.Read(Hundredths), Is.Zero);
            Assert.That(_clock.Read(Interrupt), Is.Zero);
            _clock.Write(Command, Running24);
            Run(5);
            Assert.That(_clock.Read(Hundredths), Is.EqualTo((byte)5));
        }

        /// <summary>
        /// Midnight of the last day of every month, in a common year, a leap year and the year 2000. In
        /// this clock the year counts from 1968, so the two low bits tell a leap year (AN9803).
        /// </summary>
        [TestCase(1999, 1, 31)]
        [TestCase(1999, 2, 28)]
        [TestCase(1999, 3, 31)]
        [TestCase(1999, 4, 30)]
        [TestCase(1999, 5, 31)]
        [TestCase(1999, 6, 30)]
        [TestCase(1999, 7, 31)]
        [TestCase(1999, 8, 31)]
        [TestCase(1999, 9, 30)]
        [TestCase(1999, 10, 31)]
        [TestCase(1999, 11, 30)]
        [TestCase(1999, 12, 31)]
        [TestCase(2000, 2, 29)]
        [TestCase(1988, 2, 29)]
        public void LastDayOfAMonth_IsFollowedByTheFirst(int year, int month, int lastDay)
        {
            Set(year - 1968, month, lastDay - 1, 2, 23, 59, 59, 99);
            _clock.Tick();
            AssertDate(year - 1968, month, lastDay, 3);

            Set(year - 1968, month, lastDay, 3, 23, 59, 59, 99);
            _clock.Tick();
            if (month == 12) AssertDate(year - 1968 + 1, 1, 1, 4);
            else AssertDate(year - 1968, month + 1, 1, 4);
        }

        /// <summary>
        /// The weekday goes from 6 to 0 (table 3), and the year from 99 to 0 (AN9803).
        /// </summary>
        [Test]
        public void WeekdayAndYear_StartAgainAtZero()
        {
            Set(99, 12, 31, 6, 23, 59, 59, 99);
            _clock.Tick();
            AssertDate(0, 1, 1, 0);
        }

        /// <summary>
        /// Every midnight of four years, one of them a leap year, compared with the calendar of .NET.
        /// </summary>
        [Test]
        public void AFourYearRun_FollowsTheCalendar()
        {
            DateTime day = new DateTime(1985, 1, 1);
            Set(day.Year - 1968, 1, 1, (int)day.DayOfWeek, 0, 0, 0, 0);
            for (int i = 0; i < 4 * 365 + 1; i++)
            {
                // To one hundredth before midnight by writing the time, then over it.
                _clock.Write(Hours, 23);
                _clock.Write(Minutes, 59);
                _clock.Write(Seconds, 59);
                _clock.Write(Hundredths, 99);
                _clock.Tick();
                day = day.AddDays(1);
                AssertDate(day.Year - 1968, day.Month, day.Day, (int)day.DayOfWeek);
            }
        }

        /// <summary>
        /// Table 3: in 24-hour mode 0 to 23.
        /// </summary>
        [Test]
        public void Hours24_GoFrom0To23()
        {
            for (int hour = 0; hour < 48; hour++)
            {
                _clock.Read(Hundredths);
                Assert.That(_clock.Read(Hours), Is.EqualTo((byte)(hour % 24)));
                OneHour();
            }
        }

        /// <summary>
        /// Table 3: in 12-hour mode 1 to 12 with PM in bit 7. 11:59 PM is followed by 12:00 AM and a new
        /// day, 12:59 by 1:00 of the same half.
        /// </summary>
        [Test]
        public void Hours12_GoFrom1To12_WithPmInBit7()
        {
            _clock.Write(Command, Running12);
            _clock.Write(Hours, 12);
            for (int hour = 0; hour < 48; hour++)
            {
                int face = hour % 12 == 0 ? 12 : hour % 12;
                int pm = hour % 24 >= 12 ? 0x80 : 0;
                _clock.Read(Hundredths);
                Assert.That(_clock.Read(Hours), Is.EqualTo((byte)(face | pm)), $"hour {hour}");
                Assert.That(_clock.Read(Day), Is.EqualTo((byte)(1 + hour / 24)), $"day at hour {hour}");
                OneHour();
            }
        }

        /// <summary>
        /// Table 4: every counter that moves sets its bit, the slower ones together with the faster.
        /// </summary>
        [TestCase(0, 0, 0, 0, 0x02)]
        [TestCase(0, 0, 0, 9, 0x06)]
        [TestCase(0, 0, 0, 99, 0x0E)]
        [TestCase(0, 0, 59, 99, 0x1E)]
        [TestCase(0, 59, 59, 99, 0x3E)]
        [TestCase(23, 59, 59, 99, 0x7E)]
        public void PeriodicBits_FollowTheCarries(int hour, int minute, int second, int hundredth, int bits)
        {
            // An alarm in December, so that it stays out of this test.
            _clock.Write(Alarm + 4, 12);
            Set(32, 1, 1, 6, hour, minute, second, hundredth);
            _clock.Read(Interrupt);
            _clock.Tick();
            Assert.That(_clock.Read(Interrupt), Is.EqualTo((byte)bits));
            Assert.That(_clock.Read(Interrupt), Is.Zero, "the read cleared it");
        }

        /// <summary>
        /// How often each bit comes in one day, counted by reading the status after every tick.
        /// </summary>
        [Test]
        public void PeriodicBits_ComeAsOftenAsTheyShould()
        {
            _clock.Write(Alarm + 4, 12);
            _clock.Read(Interrupt);
            int[] counts = new int[7];
            for (int i = 0; i < 2 * 360_000; i++)
            {
                _clock.Tick();
                byte status = _clock.Read(Interrupt);
                for (int bit = 0; bit < counts.Length; bit++) counts[bit] += status >> bit & 1;
            }

            Assert.That(counts, Is.EqualTo(new[] { 0, 720_000, 72_000, 7_200, 120, 2, 0 }));
        }

        /// <summary>
        /// Figure 5: the output is on when a status bit and its mask bit are 1 and the command enables
        /// it; bit 7 of the status is taken before that enable.
        /// </summary>
        [Test]
        public void Output_NeedsStatusMaskAndEnable()
        {
            _clock.Write(Interrupt, 0x04);
            _clock.Write(Command, Running24 | InterruptEnable);
            Run(9);
            Assert.That(_clock.InterruptPending, Is.False, "the hundredths are not in the mask");
            Assert.That(_clock.PeekByte(Interrupt), Is.EqualTo((byte)0x02));
            _clock.Tick();
            Assert.That(_clock.InterruptPending, Is.True);
            Assert.That(_clock.PeekByte(Interrupt), Is.EqualTo((byte)0x86));

            _clock.Write(Command, Running24);
            Assert.That(_clock.InterruptPending, Is.False, "the enable is off");
            Assert.That(_clock.PeekByte(Interrupt), Is.EqualTo((byte)0x86));
            _clock.Write(Command, Running24 | InterruptEnable);
            Assert.That(_clock.InterruptPending, Is.True);

            _clock.Write(Interrupt, 0x00);
            Assert.That(_clock.InterruptPending, Is.False, "the mask is empty");
            _clock.Write(Interrupt, 0x02);
            Assert.That(_clock.InterruptPending, Is.True, "a bit that came before its mask counts");
            Assert.That(_clock.Read(Interrupt), Is.EqualTo((byte)0x86));
            Assert.That(_clock.InterruptPending, Is.False, "the read took it");
            Assert.That(_raised, Is.EqualTo(3));
        }

        /// <summary>
        /// The Sun-3 takes 100 interrupts a second from this chip: one for each hundredth when every one
        /// is taken, one in all when none is.
        /// </summary>
        [Test]
        public void HundredthInterrupt_Comes100TimesASecond_WhenItIsTaken()
        {
            _clock.Write(Interrupt, 0x02);
            _clock.Write(Command, Running24 | InterruptEnable);
            for (int i = 0; i < 100; i++)
            {
                _clock.Tick();
                _clock.Read(Interrupt);
            }

            Assert.That(_raised, Is.EqualTo(100));
            Run(100);
            Assert.That(_raised, Is.EqualTo(101));
        }

        /// <summary>
        /// The alarm comes at the time in its registers, once.
        /// </summary>
        [Test]
        public void Alarm_ComesAtItsTime_Once()
        {
            SetAlarm(0, 0, 2, 50, 1, 1, 32, 6);
            _clock.Read(Interrupt);
            Assert.That(TicksToAlarm(1000), Is.EqualTo(250));
            Assert.That(TicksToAlarm(1000), Is.EqualTo(-1));
        }

        /// <summary>
        /// The M bit leaves a counter out: with all but the seconds left out, an alarm every minute.
        /// General note 6: for the hundredths M is the same as 0, so there is one alarm in that second.
        /// </summary>
        [Test]
        public void Alarm_LeavesOutTheCountersWithTheirMBit()
        {
            SetAlarm(0x40, 0x80, 7, 0x80, 0x80, 0x80, 0x80, 0x80);
            _clock.Read(Interrupt);
            Assert.That(TicksToAlarm(6000), Is.EqualTo(700));
            Assert.That(TicksToAlarm(12000), Is.EqualTo(6000));
            Assert.That(TicksToAlarm(12000), Is.EqualTo(6000));
        }

        /// <summary>
        /// General note 6 again: in the middle of the second an alarm with M on the hundredths waits for
        /// the next time they are 0.
        /// </summary>
        [Test]
        public void Alarm_WithMOnTheHundredths_MeansHundredthZero()
        {
            Set(32, 1, 1, 6, 0, 0, 7, 50);
            SetAlarm(0x40, 0x80, 7, 0x80, 0x80, 0x80, 0x80, 0x80);
            Assert.That(_clock.Read(Interrupt) & 1, Is.Zero);
            Assert.That(TicksToAlarm(12000), Is.EqualTo(5950));
        }

        /// <summary>
        /// The bit is set when the time becomes equal, not as long as it is: read, it stays away.
        /// </summary>
        [Test]
        public void Alarm_IsNotSetAgain_WhileTheTimeStaysEqual()
        {
            SetAlarm(0, 0, 0, 1, 1, 1, 32, 6);
            Assert.That(TicksToAlarm(10), Is.EqualTo(1));
            _clock.Write(Alarm + Minutes, 0);
            _clock.Write(Seconds, 0);
            Assert.That(_clock.Read(Interrupt) & 1, Is.Zero);
        }

        /// <summary>
        /// Every one of the eight is compared: an alarm that differs in one of them does not come.
        /// </summary>
        [TestCase(0u)]
        [TestCase(1u)]
        [TestCase(2u)]
        [TestCase(3u)]
        [TestCase(4u)]
        [TestCase(5u)]
        [TestCase(6u)]
        [TestCase(7u)]
        public void Alarm_ComparesEveryCounter(uint counter)
        {
            Set(20, 6, 15, 3, 10, 30, 30, 10);
            SetAlarm(10, 30, 30, 11, 6, 15, 20, 3);
            _clock.Write(Alarm + counter, (byte)(_clock.Read(Alarm + counter) + 1));
            _clock.Read(Interrupt);
            _clock.Tick();
            Assert.That(_clock.Read(Interrupt) & 1, Is.Zero);

            _clock.Write(Alarm + counter, (byte)(_clock.Read(Alarm + counter) - 1));
            Assert.That(_clock.Read(Interrupt) & 1, Is.EqualTo(1));
        }

        /// <summary>
        /// In 12-hour mode the alarm compares AM and PM too, and its hour register reads back with M in
        /// bit 6 and PM in bit 7.
        /// </summary>
        [Test]
        public void Alarm_In12HourMode_KnowsAmFromPm()
        {
            _clock.Write(Command, Running12);
            Set(32, 1, 1, 6, 0x07, 59, 59, 99);
            SetAlarm(0x88, 0, 0, 0, 1, 1, 32, 6);
            Assert.That(_clock.Read(Alarm + 1), Is.EqualTo((byte)0x88));
            _clock.Read(Interrupt);
            _clock.Tick();
            Assert.That(_clock.Read(Interrupt) & 1, Is.Zero, "8 in the morning");

            Set(32, 1, 1, 6, 0x87, 59, 59, 99);
            _clock.Tick();
            Assert.That(_clock.Read(Interrupt) & 1, Is.EqualTo(1), "8 in the evening");
            _clock.Write(Alarm + 1, 0x48);
            Assert.That(_clock.Read(Alarm + 1), Is.EqualTo((byte)0x48));
        }

        /// <summary>
        /// Table 2, bit 5: in test mode the hundredths are counted by the crystal, 32768 times a second.
        /// </summary>
        [Test]
        public void TestMode_CountsTheCrystal()
        {
            _clock.Write(Command, Running24 | TestMode);
            Run(100);
            _clock.Read(Hundredths);
            Assert.That(_clock.Read(Minutes) * 60 + _clock.Read(Seconds), Is.EqualTo(327));
            Assert.That(_clock.PeekByte(Hundredths), Is.EqualTo((byte)68));
        }

        /// <summary>
        /// After a reset the clock has the time of the host, in 24-hour mode, and no interrupt on.
        /// </summary>
        [Test]
        public void Reset_TakesTheTimeOfTheHost()
        {
            _clock.Write(Interrupt, 0x7F);
            _clock.Write(Command, Running24 | InterruptEnable);
            _clock.Tick();
            DateTime before = DateTime.Now;
            _clock.Reset();
            DateTime after = DateTime.Now;
            _clock.Read(Hundredths);
            DateTime time = new DateTime(1968 + _clock.Read(Year), _clock.Read(Month), _clock.Read(Day),
                _clock.Read(Hours), _clock.Read(Minutes), _clock.Read(Seconds)).AddMilliseconds(10 * _clock.PeekByte(Hundredths));
            Assert.That(time, Is.GreaterThan(before.AddMilliseconds(-10)).And.LessThanOrEqualTo(after));
            Assert.That(_clock.Read(Weekday), Is.EqualTo((byte)time.DayOfWeek));
            Assert.That(_clock.InterruptPending, Is.False);
            _clock.Tick();
            Assert.That(_clock.InterruptPending, Is.False, "the mask is empty");
        }

        private void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++) _clock.Tick();
        }

        private void OneHour()
        {
            _clock.Write(Minutes, 59);
            _clock.Write(Seconds, 59);
            _clock.Write(Hundredths, 99);
            _clock.Tick();
        }

        private void Set(int year, int month, int day, int weekday, int hour, int minute, int second, int hundredth)
        {
            _clock.Write(Year, (byte)year);
            _clock.Write(Month, (byte)month);
            _clock.Write(Day, (byte)day);
            _clock.Write(Weekday, (byte)weekday);
            _clock.Write(Hours, (byte)hour);
            _clock.Write(Minutes, (byte)minute);
            _clock.Write(Seconds, (byte)second);
            _clock.Write(Hundredths, (byte)hundredth);
        }

        private void SetAlarm(int hour, int minute, int second, int hundredth, int month, int day, int year, int weekday)
        {
            _clock.Write(Alarm + Hundredths, (byte)hundredth);
            _clock.Write(Alarm + Hours, (byte)hour);
            _clock.Write(Alarm + Minutes, (byte)minute);
            _clock.Write(Alarm + Seconds, (byte)second);
            _clock.Write(Alarm + Month, (byte)month);
            _clock.Write(Alarm + Day, (byte)day);
            _clock.Write(Alarm + Year, (byte)year);
            _clock.Write(Alarm + Weekday, (byte)weekday);
        }

        // The number of ticks until the alarm bit is set, or -1.
        private int TicksToAlarm(int most)
        {
            for (int i = 1; i <= most; i++)
            {
                _clock.Tick();
                if ((_clock.Read(Interrupt) & 1) != 0) return i;
            }

            return -1;
        }

        private void AssertDate(int year, int month, int day, int weekday)
        {
            _clock.Read(Hundredths);
            int[] date = { _clock.Read(Year), _clock.Read(Month), _clock.Read(Day), _clock.Read(Weekday), _clock.Read(Hours) };
            Assert.That(date, Is.EqualTo(new[] { year, month, day, weekday, 0 }));
        }
    }
}
