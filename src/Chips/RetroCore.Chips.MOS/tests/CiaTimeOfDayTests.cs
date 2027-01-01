//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The time of day of the 6526: counting, writing, freezing and the alarm. Sources: MOS 6526 data sheet, section
    /// Time of day clock; the transistor-level study of the 8521, section 14; the test programs in the tod folder of
    /// the C64 test programs, whose names the tests give.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaTimeOfDayTests
    {
        // A chip whose clock moves on by a tenth in every chip clock once it runs.
        private static CiaTestChip Quick()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetTodCyclesPerTenth(1);
            return cia;
        }

        // A chip whose clock stays where it is for the length of a test.
        private static CiaTestChip Slow()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetTodCyclesPerTenth(100_000);
            return cia;
        }

        private static uint Time(int hours, int minutes, int seconds, int tenths) =>
            (uint)(hours << 24 | minutes << 16 | seconds << 8 | tenths);

        private static int Bcd(int value) => value / 10 << 4 | value % 10;

        // One count of a digit pair that ends at 59, with its carry. The low digit is only compared with 9, the high one with 5.
        private static int NextSixty(int value, out bool carry)
        {
            int low = value & 0x0F;
            int high = value >> 4;
            carry = false;
            if (low != 9)
            {
                return high << 4 | (low + 1 & 0x0F);
            }
            carry = high == 5;
            return (carry ? 0 : high + 1 & 7) << 4;
        }

        private static int NextHour(int value)
        {
            int hours = value & 0x1F;
            int half = value & 0x80;
            hours = hours switch
            {
                0x09 => 0x10,
                0x12 => 0x01,
                _ => hours & 0x10 | (hours + 1 & 0x0F),
            };
            return hours | (hours == 0x12 ? half ^ 0x80 : half);
        }

        /// <summary>
        /// A whole day in tenths: every carry, 12 after 11, 1 after 12, and AM/PM turning over as the hours arrive at 12
        /// (data sheet; hour-test).
        /// </summary>
        [Test]
        public void WholeDay_InTenths()
        {
            CiaTestChip cia = Quick();
            cia.SetTime(0x92, 0, 0, 0);         // hour 12 turns the bit over: this is 12 AM
            for (int tenth = 0; tenth < 864_001; tenth++)
            {
                int hour = tenth / 36_000 % 24;
                int shown = hour % 12 == 0 ? 12 : hour % 12;
                uint expected = Time(Bcd(shown) | (hour >= 12 ? 0x80 : 0), Bcd(tenth / 600 % 60), Bcd(tenth / 10 % 60), tenth % 10);
                uint time = cia.ReadTime();
                if (time != expected)
                {
                    Assert.That(time, Is.EqualTo(expected), $"tenth {tenth}: ${time:X8}, not ${expected:X8}");
                }
                cia.Run(1);
            }
        }

        /// <summary>
        /// Every value of the tenths, also those past 9: they count up to 15 and go to 0 without a carry (fix-tsec; study,
        /// section 14).
        /// </summary>
        [Test]
        public void Tenths_FromEveryValue([Range(0, 15)] int tenths)
        {
            CiaTestChip cia = Quick();
            cia.SetTime(0x03, 0x25, 0x34, tenths);
            cia.Run(1);
            uint expected = tenths == 9 ? Time(0x03, 0x25, 0x35, 0) : Time(0x03, 0x25, 0x34, tenths + 1 & 0x0F);
            Assert.That(cia.ReadTime(), Is.EqualTo(expected));
        }

        /// <summary>
        /// Every value of the seconds and of the minutes, also those past 59: a low digit past 9 counts up to 15 and a high
        /// digit past 5 up to 7, and both go to 0 without a carry (fix-sec, fix-min; study, section 14).
        /// </summary>
        /// <param name="minutes">
        /// Try the minutes, else the seconds.
        /// </param>
        [Test]
        public void SecondsAndMinutes_FromEveryValue([Values] bool minutes)
        {
            for (int value = 0; value < 128; value++)
            {
                CiaTestChip cia = Quick();
                int next = NextSixty(value, out bool carry);
                uint expected;
                if (minutes)
                {
                    cia.SetTime(0x03, value, 0x59, 9);
                    expected = Time(carry ? 0x04 : 0x03, next, 0, 0);
                }
                else
                {
                    cia.SetTime(0x03, 0x25, value, 9);
                    expected = Time(0x03, carry ? 0x26 : 0x25, next, 0);
                }
                cia.Run(1);
                uint time = cia.ReadTime();
                Assert.That(time, Is.EqualTo(expected), $"from ${value:X2}: ${time:X8}, not ${expected:X8}");
            }
        }

        /// <summary>
        /// Every value of the hours: 9 goes to 10, 12 to 1, and any other low digit just counts, so $19 goes to $1A
        /// (fix-hour; study, section 14f). AM/PM turns over only when 12 is reached (hour-test).
        /// </summary>
        [Test]
        public void Hours_FromEveryValue()
        {
            for (int written = 0; written < 256; written++)
            {
                if ((written & 0x60) != 0)
                {
                    continue;
                }
                CiaTestChip cia = Quick();
                cia.SetTime(written, 0x59, 0x59, 9);
                int hours = (written & 0x1F) == 0x12 ? written ^ 0x80 : written;
                uint expected = Time(NextHour(hours), 0, 0, 0);
                cia.Run(1);
                uint time = cia.ReadTime();
                Assert.That(time, Is.EqualTo(expected), $"from ${hours:X2}: ${time:X8}, not ${expected:X8}");
            }
        }

        /// <summary>
        /// After a reset the clock stands at 1:00:00.0. Reads do not start it, nor do writes of hours, minutes or seconds;
        /// a write of the tenths does (powerup, write-stop).
        /// </summary>
        [Test]
        public void Reset_StopsTheClock_AndOnlyTenthsStartIt()
        {
            CiaTestChip cia = Quick();
            cia.Run(100);
            Assert.That(cia.ReadTime(), Is.EqualTo(Time(1, 0, 0, 0)));
            cia.Run(100);
            Assert.That(cia.ReadTime(), Is.EqualTo(Time(1, 0, 0, 0)), "reads do not start it");
            cia.Write(Seconds, 0x11);
            cia.Run(20);
            cia.Write(Minutes, 0x22);
            cia.Run(20);
            cia.Write(Hours, 0x05);
            cia.Run(20);
            Assert.That(cia.ReadTime(), Is.EqualTo(Time(5, 0x22, 0x11, 0)));
            cia.Write(Tenths, 3);
            cia.Run(4);
            Assert.That(cia.ReadTime(), Is.EqualTo(Time(5, 0x22, 0x11, 7)));
        }

        /// <summary>
        /// With the clock running, a write of the hours stops it, one of minutes or seconds does not, and one of the tenths
        /// lets it go on (data sheet; write-stop).
        /// </summary>
        /// <param name="register">
        /// Register written.
        /// </param>
        /// <param name="stops">
        /// The clock stands afterwards.
        /// </param>
        [TestCase(Tenths, false)]
        [TestCase(Seconds, false)]
        [TestCase(Minutes, false)]
        [TestCase(Hours, true)]
        public void Write_WhileRunning(uint register, bool stops)
        {
            CiaTestChip cia = Quick();
            cia.SetTime(0x01, 0x10, 0x20, 1);
            cia.Run(2);
            cia.Write(register, 2);
            uint written = Time(register == Hours ? 2 : 1, register == Minutes ? 2 : 0x10, register == Seconds ? 2 : 0x20, register == Tenths ? 2 : 3);
            Assert.That(cia.ReadTime(), Is.EqualTo(written));
            cia.Run(5);
            Assert.That(cia.ReadTime(), Is.EqualTo(written + (stops ? 0u : 5u)));
        }

        /// <summary>
        /// With bit 7 of control B set the four registers write the alarm: the time keeps its value, a running clock goes
        /// on and a stopped one stays stopped (write-stop).
        /// </summary>
        /// <param name="runs">
        /// The clock runs.
        /// </param>
        [Test]
        public void AlarmWrites_NeitherStopNorStart_NorChangeTheTime([Values] bool runs)
        {
            CiaTestChip cia = Quick();
            if (runs)
            {
                cia.SetTime(0x01, 0x10, 0x20, 0);
            }
            else
            {
                cia.Write(Hours, 1);
            }
            uint time = runs ? Time(1, 0x10, 0x20, 0) : Time(1, 0, 0, 0);
            uint[] registers = { Hours, Minutes, Seconds, Tenths };
            for (int i = 0; i < registers.Length; i++)
            {
                cia.Write(ControlB, 0x80);
                cia.Write(registers[i], 0x07);
                cia.Write(ControlB, 0x00);
                cia.Run(2);
                time += runs ? 2u : 0u;
                Assert.That(cia.ReadTime(), Is.EqualTo(time), $"after a write of register {registers[i]:X}");
            }
        }

        /// <summary>
        /// A read of the hours freezes all four registers until the tenths are read; the clock itself goes on (data
        /// sheet). The other two registers may be read as often as one likes, and a second read of the hours takes no new
        /// time (read-latch).
        /// </summary>
        [Test]
        public void ReadingTheHours_FreezesAllFour()
        {
            CiaTestChip cia = Quick();
            cia.SetTime(0x11, 0x59, 0x59, 8);
            Assert.That(cia.Read(Hours), Is.EqualTo(0x11));
            for (int i = 0; i < 25; i++)
            {
                cia.Run(1);
                Assert.That(cia.Read(Minutes), Is.EqualTo(0x59));
                Assert.That(cia.Read(Seconds), Is.EqualTo(0x59));
                Assert.That(cia.Read(Hours), Is.EqualTo(0x11));
            }
            Assert.That(cia.Read(Tenths), Is.EqualTo(8));
            Assert.That(cia.Read(Tenths), Is.EqualTo(3), "8 tenths and 25 more");
            Assert.That(cia.ReadTime(), Is.EqualTo(Time(0x92, 0, 2, 3)));
        }

        /// <summary>
        /// Reading tenths, seconds or minutes freezes nothing (data sheet).
        /// </summary>
        /// <param name="register">
        /// Register read.
        /// </param>
        [Test]
        public void ReadingTheOthers_FreezesNothing([Values(Tenths, Seconds, Minutes)] uint register)
        {
            CiaTestChip cia = Quick();
            cia.SetTime(0x02, 0x59, 0x59, 8);
            _ = cia.Read(register);
            cia.Run(3);
            Assert.That(cia.Read(Tenths), Is.EqualTo(1));
            Assert.That(cia.Read(Seconds), Is.Zero);
            Assert.That(cia.Read(Minutes), Is.Zero);
        }

        /// <summary>
        /// With bit 7 of control B set a read still gives the time, never the alarm (data sheet), but a read of the hours
        /// does not freeze it (study, section 14b).
        /// </summary>
        [Test]
        public void ReadingTheHours_WithTheAlarmBitSet_DoesNotFreeze()
        {
            CiaTestChip cia = Quick();
            cia.SetAlarm(Time(5, 5, 5, 5));
            cia.SetTime(0x02, 0x59, 0x59, 8);
            cia.Write(ControlB, 0x80);
            Assert.That(cia.Read(Hours), Is.EqualTo(0x02));
            Assert.That(cia.Read(Minutes), Is.EqualTo(0x59));
            cia.Run(3);
            Assert.That(cia.Read(Minutes), Is.Zero);
            Assert.That(cia.Read(Seconds), Is.Zero);
            Assert.That(cia.Read(Tenths), Is.EqualTo(1));
            Assert.That(cia.Read(Hours), Is.EqualTo(0x03));
        }

        /// <summary>
        /// Registers frozen before bit 7 of control B is set stay so when the tenths are read with the bit set; they are let
        /// go by a read of the tenths without it (a logic design made from the study of the 8521).
        /// </summary>
        [Test]
        public void ReadingTheTenths_WithTheAlarmBitSet_DoesNotLetGo()
        {
            CiaTestChip cia = Quick();
            cia.SetTime(0x02, 0, 0, 0);
            _ = cia.Read(Hours);
            cia.Run(3);
            cia.Write(ControlB, 0x80);
            Assert.That(cia.Read(Tenths), Is.Zero);
            Assert.That(cia.Read(Tenths), Is.Zero, "still frozen");
            cia.Write(ControlB, 0x00);
            Assert.That(cia.Read(Tenths), Is.Zero, "this read lets go");
            Assert.That(cia.Read(Tenths), Is.EqualTo(3));
        }

        /// <summary>
        /// The alarm flag comes when counting brings the time to the alarm, at each kind of carry, and not before (data
        /// sheet; alarm). It comes once.
        /// </summary>
        /// <param name="time">
        /// Time before, as it is written: hour 12 turns AM/PM over.
        /// </param>
        /// <param name="alarm">
        /// Time one tenth later.
        /// </param>
        [TestCase(0x01000000u, 0x01000001u)]
        [TestCase(0x01000008u, 0x01000009u)]
        [TestCase(0x01000009u, 0x01000100u)]
        [TestCase(0x01000909u, 0x01001000u)]
        [TestCase(0x01005909u, 0x01010000u)]
        [TestCase(0x01095909u, 0x01100000u)]
        [TestCase(0x01595909u, 0x02000000u)]
        [TestCase(0x09595909u, 0x10000000u)]
        [TestCase(0x11595909u, 0x92000000u)]
        [TestCase(0x91595909u, 0x12000000u)]
        [TestCase(0x92595909u, 0x01000000u)]
        public void Alarm_ComesWithTheCount(uint time, uint alarm)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetTodCyclesPerTenth(60);
            cia.SetAlarm(alarm);
            cia.Run(Settle);
            _ = cia.Read(Interrupt);        // the alarm may have met the time of the reset on its way
            cia.SetTime((int)(time >> 24), (int)(time >> 16), (int)(time >> 8), (int)time);
            cia.Run(30);
            Assert.That(cia.Read(Interrupt), Is.Zero, "a tenth early");
            cia.Run(60);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm), "half a tenth later");
            for (int i = 0; i < 10; i++)
            {
                cia.Run(60);
                Assert.That(cia.Read(Interrupt), Is.Zero, "once");
            }
        }

        /// <summary>
        /// Every bit is compared, AM/PM too (study, section 14g): an alarm that differs in any one bit does not come, and
        /// the bits that are not there do not matter.
        /// </summary>
        [Test]
        public void Alarm_ComparesEveryBit()
        {
            const uint Now = 0x91452706;
            for (int bit = 0; bit < 32; bit++)
            {
                CiaTestChip cia = Slow();
                cia.SetAlarm(Now ^ 1u << bit);
                cia.SetTime(0x91, 0x45, 0x27, 6);
                cia.Run(Settle);
                bool there = (0x9F7F7F0Fu >> bit & 1) != 0;
                Assert.That(cia.Read(Interrupt), Is.EqualTo(there ? 0 : FromAlarm), $"bit {bit}");
            }
        }

        /// <summary>
        /// A write of the time that makes it equal to the alarm gives the flag, whichever register is the last (alarm,
        /// alarm-cond).
        /// </summary>
        /// <param name="last">
        /// The register that is written last.
        /// </param>
        [Test]
        public void Alarm_ComesWithAWriteOfTheTime([Values(Tenths, Seconds, Minutes, Hours)] uint last)
        {
            CiaTestChip cia = Slow();
            cia.SetAlarm(Time(0x07, 0x06, 0x05, 4));
            for (uint register = Tenths; register <= Hours; register++)
            {
                if (register != last)
                {
                    cia.Write(register, (int)(register - Tenths + 4));
                }
            }
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.Zero, "one register is still another");
            cia.Write(last, (int)(last - Tenths + 4));
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm));
        }

        /// <summary>
        /// A write of the alarm that makes it equal to the time gives the flag, with the clock running or stopped
        /// (alarm-cond2).
        /// </summary>
        /// <param name="last">
        /// The register that is written last.
        /// </param>
        /// <param name="runs">
        /// The clock runs.
        /// </param>
        [Test]
        public void Alarm_ComesWithAWriteOfTheAlarm([Values(Tenths, Seconds, Minutes, Hours)] uint last, [Values] bool runs)
        {
            CiaTestChip cia = Slow();
            cia.SetTime(0x07, 0x06, 0x05, 4);
            if (!runs)
            {
                cia.Write(Hours, 0x07);
            }
            cia.Write(ControlB, 0x80);
            for (uint register = Tenths; register <= Hours; register++)
            {
                if (register != last)
                {
                    cia.Write(register, (int)(register - Tenths + 4));
                }
            }
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.Zero, "one register is still another");
            cia.Write(last, (int)(last - Tenths + 4));
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm));
        }

        /// <summary>
        /// As long as time and alarm stay equal there is no second flag, also when the same values are written again
        /// (0alarm, 1alarm, 4tod, 5tod, 6tod). When they part and meet again, it comes again.
        /// </summary>
        /// <param name="alarmSide">
        /// Write the alarm again, else the time.
        /// </param>
        [Test]
        public void Alarm_ComesOnceWhileTheyStayEqual([Values] bool alarmSide)
        {
            CiaTestChip cia = Slow();
            cia.SetAlarm(Time(0x07, 0x06, 0x05, 4));
            cia.SetTime(0x07, 0x06, 0x05, 4);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm));
            cia.Run(200);
            Assert.That(cia.Read(Interrupt), Is.Zero);

            cia.Write(ControlB, alarmSide ? 0x80 : 0x00);
            for (uint register = Tenths; register <= Hours; register++)
            {
                cia.Write(register, (int)(register - Tenths + 4));
                cia.Run(Settle);
                Assert.That(cia.Read(Interrupt), Is.Zero, $"the same value in register {register:X}");
            }

            cia.Write(Seconds, 0x30);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.Zero, "apart");
            cia.Write(Seconds, 0x05);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm), "together again");
        }

        /// <summary>
        /// Hour 12 written to the alarm keeps its AM/PM bit (hour-test, ampmtest): written to the time with the opposite
        /// bit, it is the same hour.
        /// </summary>
        /// <param name="alarm">
        /// Hours of the alarm.
        /// </param>
        /// <param name="written">
        /// Hours written to the time.
        /// </param>
        /// <param name="equal">
        /// They meet.
        /// </param>
        [TestCase(0x12, 0x92, true)]
        [TestCase(0x92, 0x12, true)]
        [TestCase(0x12, 0x12, false)]
        [TestCase(0x92, 0x92, false)]
        public void Alarm_HourTwelveIsStoredAsWritten(int alarm, int written, bool equal)
        {
            CiaTestChip cia = Slow();
            cia.SetAlarm(Time(alarm, 0x10, 0x20, 3));
            cia.SetTime(written, 0x10, 0x20, 3);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(equal ? FromAlarm : 0));
        }

        /// <summary>
        /// The freezing of the registers does not hold the alarm back: it looks at the running clock.
        /// </summary>
        [Test]
        public void Alarm_ComesWhileTheRegistersAreFrozen()
        {
            CiaTestChip cia = Quick();
            cia.SetAlarm(Time(0x03, 0, 1, 2));
            cia.SetTime(0x03, 0, 0, 0);
            _ = cia.Read(Hours);
            cia.Run(12 + Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm));
            Assert.That(cia.Read(Tenths), Is.Zero, "still frozen");
        }
    }
}
