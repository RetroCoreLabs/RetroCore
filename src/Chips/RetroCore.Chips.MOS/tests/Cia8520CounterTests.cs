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
    /// The 24-bit counter of the 8520 and its one-shot timers. Sources: Commodore 8520 specification, drawing 318029,
    /// sections 1.5.7 and 1.5.10; Amiga Hardware Reference Manual, 3rd edition, appendix F; the transistor-level study of
    /// the 8520R4 by F. Wolf and D. Müller, sections 7a, 8e and 14b.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class Cia8520CounterTests
    {
        private static CiaTestChip NewChip() => new CiaTestChip(DeviceType.CIA8520);

        /// <summary>
        /// The carry into every bit: from one below each power of two (specification, 1.5.10).
        /// </summary>
        /// <param name="bit">
        /// The bit that the carry reaches; 24 is past the end.
        /// </param>
        [Test]
        public void Counter_CarriesIntoEveryBit([Range(0, 24)] int bit)
        {
            CiaTestChip cia = NewChip();
            cia.SetCount((1 << bit) - 1);
            cia.PulseTod(1);
            Assert.That(cia.ReadCount(), Is.EqualTo(1 << bit & 0xFFFFFF));
            cia.PulseTod(1);
            Assert.That(cia.ReadCount(), Is.EqualTo((1 << bit) + 1 & 0xFFFFFF));
        }

        /// <summary>
        /// It goes on by one for each rising edge, with no divider (specification, 1.5.10).
        /// </summary>
        [Test]
        public void Counter_CountsEveryPulse()
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(0x12FE00);
            for (int i = 1; i <= 0x500; i++)
            {
                cia.PulseTod(1);
                Assert.That(cia.ReadCount(), Is.EqualTo(0x12FE00 + i));
            }
        }

        /// <summary>
        /// Control A bit 7, the 50/60 Hz choice of the 6526, has no effect and reads 0 (study, section 7a).
        /// </summary>
        [Test]
        public void ControlABitSeven_DoesNothing()
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(0);
            for (int i = 1; i <= 20; i++)
            {
                cia.Write(ControlA, i % 2 == 0 ? 0x80 : 0x00);
                Assert.That(cia.Read(ControlA), Is.Zero);
                cia.PulseTod(1);
                Assert.That(cia.ReadCount(), Is.EqualTo(i));
            }
        }

        /// <summary>
        /// After a reset the counter is 0 and stands (study, section 14b); a write of the low byte starts it.
        /// </summary>
        [Test]
        public void Reset_StopsTheCounterAtZero()
        {
            CiaTestChip cia = NewChip();
            cia.PulseTod(5);
            Assert.That(cia.ReadCount(), Is.Zero);
            cia.SetCount(0x123456);
            cia.PulseTod(1);
            cia.Chip.Reset();
            cia.PulseTod(5);
            Assert.That(cia.ReadCount(), Is.Zero);
            cia.Write(Seconds, 0x20);
            cia.PulseTod(5);
            Assert.That(cia.ReadCount(), Is.EqualTo(0x2000), "the middle byte does not start it");
            cia.Write(Tenths, 0);
            cia.PulseTod(5);
            Assert.That(cia.ReadCount(), Is.EqualTo(0x2005));
        }

        /// <summary>
        /// Writes while it runs: the high byte stops it, the middle byte does not, the low byte lets it go on
        /// (specification, 1.5.10).
        /// </summary>
        /// <param name="register">
        /// Register written.
        /// </param>
        /// <param name="expected">
        /// The counter after the write and three pulses.
        /// </param>
        [TestCase(Tenths, 0x010277 + 3)]
        [TestCase(Seconds, 0x017705 + 3)]
        [TestCase(Minutes, 0x770205)]
        public void Write_WhileRunning(uint register, int expected)
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(0x010203);
            cia.PulseTod(2);
            cia.Write(register, 0x77);
            cia.PulseTod(3);
            Assert.That(cia.ReadCount(), Is.EqualTo(expected));
        }

        /// <summary>
        /// With control B bit 7 set the three registers write the alarm only: the counter keeps its value, and neither
        /// stops nor starts (specification, 1.5.10).
        /// </summary>
        /// <param name="runs">
        /// The counter runs.
        /// </param>
        [Test]
        public void AlarmWrites_LeaveTheCounter([Values] bool runs)
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(0x010203);
            if (!runs)
            {
                cia.Write(Minutes, 0x01);
            }
            int count = 0x010203;
            for (uint register = Tenths; register <= Minutes; register++)
            {
                cia.Write(ControlB, 0x80);
                cia.Write(register, 0x55);
                cia.Write(ControlB, 0x00);
                cia.PulseTod(2);
                count += runs ? 2 : 0;
                Assert.That(cia.ReadCount(), Is.EqualTo(count));
            }
        }

        /// <summary>
        /// A read of the high byte freezes the three registers until the low byte is read; reads of the other two freeze
        /// nothing (specification, 1.5.10).
        /// </summary>
        [Test]
        public void HighByteRead_FreezesUntilTheLowByteIsRead()
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(0x00FFFE);
            _ = cia.Read(Tenths);
            _ = cia.Read(Seconds);
            cia.PulseTod(1);
            Assert.That(cia.Read(Tenths), Is.EqualTo(0xFF), "not frozen");
            Assert.That(cia.Read(Minutes), Is.Zero);
            for (int i = 0; i < 5; i++)
            {
                cia.PulseTod(1);
                Assert.That(cia.Read(Seconds), Is.EqualTo(0xFF));
                Assert.That(cia.Read(Minutes), Is.Zero);
            }
            Assert.That(cia.Read(Tenths), Is.EqualTo(0xFF));
            Assert.That(cia.Read(Tenths), Is.EqualTo(0x04), "it went on meanwhile");
            Assert.That(cia.ReadCount(), Is.EqualTo(0x010004));
        }

        /// <summary>
        /// With control B bit 7 set a read of the high byte does not freeze (study, section 14b).
        /// </summary>
        [Test]
        public void HighByteRead_WithTheAlarmBitSet_DoesNotFreeze()
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(0x00FFFF);
            cia.Write(ControlB, 0x80);
            Assert.That(cia.Read(Minutes), Is.Zero, "the counter, not the alarm");
            cia.PulseTod(1);
            Assert.That(cia.Read(Seconds), Is.Zero);
            Assert.That(cia.Read(Minutes), Is.EqualTo(1));
        }

        /// <summary>
        /// The alarm compares all 24 bits (specification, 1.5.10): one that differs in any single bit does not come.
        /// </summary>
        /// <param name="bit">
        /// The bit that differs; 24 for none.
        /// </param>
        [Test]
        public void Alarm_ComparesEveryBit([Range(0, 24)] int bit)
        {
            CiaTestChip cia = NewChip();
            cia.SetAlarm((uint)(0x5AC396 ^ (1 << bit & 0xFFFFFF)));
            cia.SetCount(0x5AC395);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(bit <= 1 ? AlarmIf((0x5AC396 ^ 1 << bit) == 0x5AC395) : 0), "before the pulse");
            cia.PulseTod(1);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(AlarmIf(bit == 24)));
            cia.Run(200);
            Assert.That(cia.Read(Interrupt), Is.Zero, "once");
        }

        /// <summary>
        /// The alarm comes at each kind of carry (specification, 1.5.10), and with a write that makes counter and alarm
        /// equal.
        /// </summary>
        /// <param name="alarm">
        /// The alarm.
        /// </param>
        [TestCase(0x000001)]
        [TestCase(0x000100)]
        [TestCase(0x000800)]
        [TestCase(0x010000)]
        [TestCase(0x800000)]
        [TestCase(0xFFFFFF)]
        [TestCase(0x000000)]
        public void Alarm_ComesWithTheCount_AndWithAWrite(int alarm)
        {
            CiaTestChip cia = NewChip();
            cia.SetCount(alarm - 3 & 0xFFFFFF);
            cia.SetAlarm((uint)alarm);
            cia.Run(Settle);
            _ = cia.Read(Interrupt);
            cia.PulseTod(2);
            Assert.That(cia.Read(Interrupt), Is.Zero, "one early");
            cia.PulseTod(1);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm));
            cia.PulseTod(1);
            Assert.That(cia.Read(Interrupt), Is.Zero);
            cia.SetCount(alarm);
            cia.Run(Settle);
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FromAlarm), "written");
        }

        /// <summary>
        /// One-shot mode: writing the high byte loads the counter and starts the timer, whatever the run bit was
        /// (specification, 1.5.7; Hardware Reference Manual, page 342). The run bit reads 1 afterwards (study, section 8e),
        /// and the timer runs once.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void OneShot_TheHighByteLoadsAndStarts([Values(TimerA, TimerB)] uint timer)
        {
            for (int latch = 1; latch <= 300; latch++)
            {
                CiaTestChip cia = NewChip();
                cia.Write(ControlOf(timer), 0x08);
                cia.Run(Settle);
                cia.Write(timer, latch);
                cia.Run(Settle);
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x08), "the low byte starts nothing");
                cia.Write(timer + 1, latch >> 8);
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x09), "the run bit reads 1");
                cia.Run(2);
                Assert.That(cia.Counter(timer), Is.EqualTo(latch), "W+2");
                cia.Run(latch + 4);
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x08), $"latch {latch}, stopped");
                Assert.That(cia.Counter(timer), Is.EqualTo(latch));
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FlagOf(timer)));
                cia.Run(2 * latch + 10);
                Assert.That(cia.Read(Interrupt), Is.Zero, "once");
            }
        }

        /// <summary>
        /// The clocks of that start are those of a load and start in one write: load in W+2, first count in W+4, underflow
        /// in W + 3 + n (a logic design made from the study of the chip).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="latch">
        /// Latch value.
        /// </param>
        /// <param name="runs">
        /// The timer is running already.
        /// </param>
        [Test]
        public void OneShot_TheHighByteStartsLikeLoadAndStart(
            [Values(TimerA, TimerB)] uint timer, [Values(1, 2, 5, 300)] int latch, [Values] bool runs)
        {
            CiaTestChip cia = NewChip();
            cia.Write(ControlOf(timer), 0x08);
            cia.Run(Settle);
            if (runs)
            {
                cia.SetLatch(timer, 1000);
                cia.Run(Settle);
            }
            cia.SetLatch(timer, latch);
            cia.Run(2);
            for (int i = 0; i < latch; i++)
            {
                cia.Run(1);
                Assert.That(cia.Counter(timer), Is.EqualTo(latch - i), $"W+{i + 3}");
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x09), $"W+{i + 3}");
            }
            cia.Run(1);
            Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x08), "W+3+n");
            Assert.That(cia.Counter(timer), Is.EqualTo(latch), "W+3+n");
        }

        /// <summary>
        /// The high byte written while the one-shot timer runs starts it again from the new value (study, section 8e), at any
        /// moment of the run. The clock itself is checked by the test before this one.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="wait">
        /// Clocks between the first start and the second.
        /// </param>
        [Test]
        public void OneShot_TheHighByteStartsItAgain([Values(TimerA, TimerB)] uint timer, [Range(1, 38)] int wait)
        {
            const int Latch = 25;
            CiaTestChip cia = NewChip();
            cia.Write(ControlOf(timer), 0x08);
            cia.Run(Settle);
            cia.SetLatch(timer, 40);
            cia.Run(wait);
            cia.SetLatch(timer, Latch);
            cia.Run(Latch);
            Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x09), "a whole run from the new value");
            Assert.That(cia.Peek(Interrupt), Is.Zero);
            cia.Run(5);
            Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x08));
            Assert.That(cia.Read(Interrupt), Is.EqualTo(FlagOf(timer)));
            cia.Run(60);
            Assert.That(cia.Read(Interrupt), Is.Zero, "one run, one flag");
        }

        /// <summary>
        /// Neither the low byte, nor the high byte in continuous mode, starts a timer; and the high byte of one timer
        /// leaves the other alone (specification, 1.5.7).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void HighByte_StartsOnlyAOneShotTimer([Values(TimerA, TimerB)] uint timer)
        {
            uint other = timer == TimerA ? TimerB : TimerA;
            CiaTestChip cia = NewChip();
            cia.Write(ControlOf(other), 0x08);
            cia.Run(Settle);
            cia.Write(other, 5);
            cia.SetLatch(timer, 5);
            cia.Run(50);
            Assert.That(cia.Read(ControlA) & 1, Is.Zero);
            Assert.That(cia.Read(ControlB) & 1, Is.Zero);
            Assert.That(cia.Read(Interrupt), Is.Zero);
            Assert.That(cia.Counter(timer), Is.EqualTo(5), "loaded, as in the 6526");
            Assert.That(cia.Counter(other), Is.EqualTo(0xFFFF));
        }

        private static int AlarmIf(bool equal) => equal ? FromAlarm : 0;
    }
}
