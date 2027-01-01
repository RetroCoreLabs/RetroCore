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
    /// The two timers clock by clock. W is the clock of a write, U the clock in which the counter shows its latch
    /// value again. Sources: MOS 6526 data sheet, sections Interval timers and Input mode; W. Lorenz, A
    /// Software Model of the CIA6526 (period, values seen, one-shot); the C64 test programs cia1tb123, cia2tb123
    /// (start, stop, load), cia1ta, reload0, loadth (latch), oneshot, flipos and cnto2; the transistor-level
    /// study of the 8521 by F. Wolf and D. Müller, section 8.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaTimerClockTests
    {
        /// <summary>
        /// What a counter does in one clock.
        /// </summary>
        private enum Step
        {
            Keep,
            Count,
            Load,
        }

        // Counter value a number of clocks after an underflow, for a timer that runs on: latch, latch, latch-1 .. 1.
        private static int ValueAfter(long clocks, int latch)
        {
            int inPeriod = (int)(clocks % (latch + 1));
            return inPeriod == 0 ? latch : latch - inPeriod + 1;
        }

        /// <summary>
        /// Every start, stop and load, in the four clocks after the write and ten more (cia1tb123, cia2tb123). The
        /// counter and the latch hold different values. The sweep moves the counter over a border between its two
        /// bytes.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="before">
        /// Run bit before.
        /// </param>
        /// <param name="after">
        /// Load and run bit written.
        /// </param>
        /// <param name="steps">
        /// What happens at W+1, W+2, W+3 and W+4: k keep, c count, l load.
        /// </param>
        [Test]
        public void StartStopLoad_ClockByClock(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(TimerA, TimerB)] uint timer,
            [Values("00-01 kkcc", "00-10 klkk", "00-11 klkc", "01-11 clkc", "01-10 clkk", "01-00 cckk", "00-00 kkkk", "01-01 cccc")] string line)
        {
            const int Latch = 0x4321;
            int before = line[1] - '0';
            int after = (line[3] - '0') << 4 | (line[4] - '0');
            string steps = line[6..];
            uint control = ControlOf(timer);
            for (int sweep = 0; sweep < 40; sweep++)
            {
                CiaTestChip cia = new CiaTestChip(part);
                cia.SetLatch(timer, 0x1210);
                cia.Write(control, 0x01);
                cia.Run(Settle);
                cia.SetLatch(timer, Latch);          // running: into the latch only
                cia.Run(sweep);
                if (before == 0)
                {
                    cia.Write(control, 0x00);
                    cia.Run(Settle);
                }

                int value = cia.Counter(timer);
                Assert.That(value, Is.InRange(0x11D0, 0x1210), "the counter must not be the latch");
                cia.Write(control, after);
                for (int i = 0; i < 14; i++)
                {
                    cia.Run(1);
                    Step step = i >= 4
                        ? ((after & 1) != 0 ? Step.Count : Step.Keep)
                        : steps[i] switch { 'k' => Step.Keep, 'c' => Step.Count, _ => Step.Load };
                    value = step switch { Step.Count => value - 1, Step.Load => Latch, _ => value };
                    Assert.That(cia.Counter(timer), Is.EqualTo(value), $"W+{i + 1}, sweep {sweep}");
                }
                Assert.That(cia.Read(control), Is.EqualTo(after & 1), "the load bit is not kept");
            }
        }

        /// <summary>
        /// The clock source changes over two clocks after the write, as a stop and a start do (cnto2). The other
        /// source gives no counts: CNT stays high and timer A stands.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="source">
        /// Bits 5 and 6 of the other source.
        /// </param>
        [TestCase(TimerA, 0x20)]
        [TestCase(TimerB, 0x20)]
        [TestCase(TimerB, 0x40)]
        [TestCase(TimerB, 0x60)]
        public void ClockSource_ChangesOverLikeStopAndStart(uint timer, int source)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetCntInput(true);
            cia.SetLatch(timer, 0x0110);
            cia.Write(ControlOf(timer), 0x01);
            cia.Run(Settle);

            int value = cia.Counter(timer);
            cia.Write(ControlOf(timer), 0x01 | source);
            int[] away = { 1, 2, 2, 2, 2, 2, 2, 2 };
            for (int i = 0; i < away.Length; i++)
            {
                cia.Run(1);
                Assert.That(cia.Counter(timer), Is.EqualTo(value - away[i]), $"away, W+{i + 1}");
            }

            value = cia.Counter(timer);
            cia.Write(ControlOf(timer), 0x01);
            int[] back = { 0, 0, 1, 2, 3, 4, 5, 6 };
            for (int i = 0; i < back.Length; i++)
            {
                cia.Run(1);
                Assert.That(cia.Counter(timer), Is.EqualTo(value - back[i]), $"back, W+{i + 1}");
            }
        }

        /// <summary>
        /// Two control writes in clocks that follow each other: the load bit of the second one counts. The source is
        /// a logic design made from the study of the 8521, checked on real chips.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="secondLoads">
        /// The load bit is in the second write, else in the first.
        /// </param>
        [Test]
        public void LoadBit_TheSecondOfTwoWritesCounts([Values(TimerA, TimerB)] uint timer, [Values] bool secondLoads)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(timer, 0x0777);
            cia.Write(timer, 0x11);                 // latch only, the timer stands
            cia.Run(Settle);
            cia.Write(ControlOf(timer), secondLoads ? 0x00 : 0x10);
            cia.Run(1);
            cia.Write(ControlOf(timer), secondLoads ? 0x10 : 0x00);
            cia.Run(Settle);
            Assert.That(cia.Counter(timer), Is.EqualTo(secondLoads ? 0x0711 : 0x0777));
        }

        /// <summary>
        /// A start in W with n in the counter: U = W + 2 + n. Load and start with n in the latch: U = W + 3 + n
        /// (measured by cia-sdr-init and cia-sdr-delay with n = 50). After U the counter gives latch, latch, latch - 1
        /// and so on down to 1; the zero is never seen (Lorenz). The flag comes in U on a 6526.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="load">
        /// Load and start in one write.
        /// </param>
        [Test]
        public void Underflow_ComesInItsClock_ForEveryLatch(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(TimerA, TimerB)] uint timer,
            [Values] bool load)
        {
            for (int latch = 1; latch <= 300; latch++)
            {
                CiaTestChip cia = new CiaTestChip(part);
                cia.SetLatch(timer, latch);
                cia.Run(Settle);
                cia.Write(ControlOf(timer), load ? 0x11 : 0x01);
                long underflow = cia.Now + (load ? 3 : 2) + latch;
                while (cia.Now < underflow + 2 * latch + 4)
                {
                    cia.Run(1);
                    long since = cia.Now - underflow;
                    int expected = since < 0 ? (int)Math.Min(-since, latch) : ValueAfter(since, latch);
                    int value = cia.Counter(timer);
                    if (value != expected)
                    {
                        Assert.That(value, Is.EqualTo(expected), $"latch {latch}, {since} clocks from U");
                    }
                    bool flag = (cia.Peek(Interrupt) & FlagOf(timer)) != 0;
                    if (part == DeviceType.CIA6526R1 && flag != since >= 0)
                    {
                        Assert.That(flag, Is.EqualTo(since >= 0), $"flag, latch {latch}, {since} clocks from U");
                    }
                }
            }
        }

        /// <summary>
        /// All 16 bits count: from $FFFF down to 1 and back to $FFFF, a period of latch + 1 (Lorenz).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Counter_GoesThroughAllItsValues([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(ControlOf(timer), 0x01);       // $FFFF since the reset
            cia.Run(2);
            for (int value = 0xFFFF; value >= 1; value--)
            {
                Assert.That(cia.Counter(timer), Is.EqualTo(value));
                cia.Run(1);
            }
            Assert.That(cia.Counter(timer), Is.EqualTo(0xFFFF), "U");
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FlagOf(timer)));
            cia.Run(1);
            Assert.That(cia.Counter(timer), Is.EqualTo(0xFFFF), "U+1");
            cia.Run(1);
            Assert.That(cia.Counter(timer), Is.EqualTo(0xFFFE), "U+2");
        }

        /// <summary>
        /// Latch bytes with the timer stopped: the low byte goes into the latch only, the high byte takes the whole
        /// latch into the counter (data sheet, Input mode). All values of both bytes. The counter is read from W+2 on.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void LatchWrite_Stopped_TheHighByteLoadsTheCounter(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip(part);
            int counter = 0xFFFF;
            for (int low = 0; low < 256; low++)
            {
                for (int high = 0; high < 256; high += low % 16 == 0 ? 1 : 51)
                {
                    cia.Write(timer, low);
                    cia.Run(2);
                    int value = cia.Counter(timer);
                    if (value != counter)
                    {
                        Assert.That(value, Is.EqualTo(counter), "after the low byte");
                    }
                    cia.Write(timer + 1, high);
                    cia.Run(2);
                    counter = high << 8 | low;
                    value = cia.Counter(timer);
                    if (value != counter)
                    {
                        Assert.That(value, Is.EqualTo(counter), "after the high byte");
                    }
                }
            }
        }

        /// <summary>
        /// A latch byte written while the timer runs, in every clock around an underflow U: written in U or before it,
        /// the byte is in the counter after U; written later, it waits for the next underflow (data sheet, Input mode;
        /// cia1ta and reload0). The low byte, the high byte and the whole following period.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="high">
        /// Write the high byte.
        /// </param>
        /// <param name="offset">
        /// Clocks from U to the write.
        /// </param>
        [Test]
        public void LatchWrite_Running_AroundTheUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(TimerA, TimerB)] uint timer,
            [Values] bool high,
            [Range(-6, 6)] int offset)
        {
            const int Old = 20;
            int written = high ? 0x0114 : 0x0009;
            CiaTestChip cia = new CiaTestChip(part);
            cia.SetLatch(timer, Old);
            cia.Write(ControlOf(timer), 0x11);
            long underflow = cia.Now + 3 + Old;
            cia.RunTo(underflow + offset);
            cia.Write(high ? timer + 1 : timer, high ? 1 : 9);

            int first = offset <= 0 ? written : Old;
            long second = underflow + first + 1;
            for (int i = 0; i < 2 * written + 60; i++)
            {
                cia.Run(1);
                if (cia.Now < underflow + offset + 2)
                {
                    continue;       // no program can read this early
                }
                long since = cia.Now - underflow;
                int expected = since < 0 ? (int)-since
                    : cia.Now < second ? ValueAfter(since, first)
                    : ValueAfter(cia.Now - second, written);
                Assert.That(cia.Counter(timer), Is.EqualTo(expected), $"U{since:+0;-0;+0}");
            }
        }

        /// <summary>
        /// The same at a load asked for with the load bit: the counter is loaded in W+2, and a latch byte written in
        /// that clock goes in, one written a clock later does not (cia1ta, reload0).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="late">
        /// Clocks from W to the latch write.
        /// </param>
        [Test]
        public void LatchWrite_AroundAForcedLoad([Values(TimerA, TimerB)] uint timer, [Range(0, 5)] int late)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(timer, 0x0230);
            cia.Run(Settle);
            cia.Write(ControlOf(timer), 0x10);
            cia.Run(late);
            cia.Write(timer, 0x77);                  // stopped: the low byte itself loads nothing
            cia.Run(Settle);
            Assert.That(cia.Counter(timer), Is.EqualTo(late <= 2 ? 0x0277 : 0x0230));
        }

        /// <summary>
        /// Latch 0 on phi2 underflows in every clock (Lorenz): the flag is back one clock after each read, from W + 3
        /// on at the latest, and the counter stays 0.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void LatchZero_UnderflowsInEveryClock([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(timer, 0);
            cia.Run(Settle);
            Assert.That(cia.Counter(timer), Is.Zero);
            Assert.That(cia.Peek(Interrupt), Is.Zero, "a 0 in a stopped counter is no underflow");
            cia.Write(ControlOf(timer), 0x11);
            cia.Run(2);
            _ = cia.Read(Interrupt);
            for (int i = 0; i < 50; i++)
            {
                cia.Run(1);
                Assert.That(cia.Counter(timer), Is.Zero);
                if (timer == TimerA)
                {
                    Assert.That(cia.Read(Interrupt), Is.EqualTo(FromTimerA), $"W+{i + 3}");
                }
            }
            Assert.That(cia.Peek(ControlOf(timer)), Is.EqualTo(0x01), "it runs on");
        }

        /// <summary>
        /// The first of these underflows after a load and start: U = W + 3 + n, taken for n = 0 as it stands. The programs it
        /// was measured with use other latch values.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void LatchZero_TheFirstUnderflowIsInTheThirdClock([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatchOnly(timer, 0);
            cia.Run(Settle);
            Assert.That(cia.Counter(timer), Is.Not.Zero);
            cia.Write(ControlOf(timer), 0x11);
            cia.Run(2);
            Assert.That(cia.Peek(Interrupt), Is.Zero, "W+2");
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FlagOf(timer)), "W+3");
        }

        /// <summary>
        /// A new latch value written while a timer with latch 0 runs is counted at once (reload0): the write clock is
        /// the underflow clock, and the next one is latch + 1 clocks later.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void LatchZero_ANewValueIsCountedFromItsWrite([Values(TimerA, TimerB)] uint timer)
        {
            for (int latch = 1; latch < 256; latch++)
            {
                CiaTestChip cia = new CiaTestChip();
                cia.SetLatch(timer, 0);
                cia.Write(ControlOf(timer), 0x11);
                cia.Run(Settle + latch % 3);
                cia.Write(timer, latch);
                for (int since = 1; since < 2 * latch + 4; since++)
                {
                    cia.Run(1);
                    if (since < 2)
                    {
                        continue;       // no program can read this early
                    }
                    int value = cia.Counter(timer);
                    if (value != ValueAfter(since, latch))
                    {
                        Assert.That(value, Is.EqualTo(ValueAfter(since, latch)), $"latch {latch}, W+{since}");
                    }
                }
            }
        }

        /// <summary>
        /// One-shot: the timer runs once. The run bit reads 0 from U on, and the counter stays at the latch value
        /// (data sheet, One-shot/continuous; oneshot).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void OneShot_StopsInTheClockOfItsUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            for (int latch = 1; latch <= 60; latch++)
            {
                CiaTestChip cia = new CiaTestChip(part);
                cia.SetLatch(timer, latch);
                cia.Run(Settle);
                cia.Write(ControlOf(timer), 0x19);
                long underflow = cia.Now + 3 + latch;
                while (cia.Now < underflow + latch + 20)
                {
                    cia.Run(1);
                    long since = cia.Now - underflow;
                    Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(since < 0 ? 0x09 : 0x08), $"latch {latch}, {since} from U");
                    if (since >= 0)
                    {
                        Assert.That(cia.Counter(timer), Is.EqualTo(latch), $"latch {latch}, {since} from U");
                    }
                }
                Assert.That(cia.Read(Interrupt), Is.EqualTo(FlagOf(timer)));
                cia.Run(latch + 20);
                Assert.That(cia.Read(Interrupt), Is.Zero, "no second underflow");

                // Started again it does the same from the latch value it stands at.
                cia.Write(ControlOf(timer), 0x09);
                cia.Run(latch + 1);
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x09), "W+1+n");
                cia.Run(1);
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x08), "W+2+n");
            }
        }

        /// <summary>
        /// The one-shot bit set while the timer runs, in every clock before the underflow and in it. Up to one clock
        /// before, the timer stops at this underflow; in the underflow clock it is too late and the timer stops at the
        /// next one (Lorenz; oneshot).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="offset">
        /// Clocks from U to the write.
        /// </param>
        [Test]
        public void OneShotBit_SetNearTheUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(TimerA, TimerB)] uint timer,
            [Range(-6, 3)] int offset)
        {
            const int Latch = 12;
            CiaTestChip cia = new CiaTestChip(part);
            cia.SetLatch(timer, Latch);
            cia.Write(ControlOf(timer), 0x11);
            long underflow = cia.Now + 3 + Latch;
            cia.RunTo(underflow + offset);
            cia.Write(ControlOf(timer), 0x09);
            long stop = offset < 0 ? underflow : underflow + Latch + 1;
            for (int i = 0; i < 50; i++)
            {
                cia.Run(1);
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(cia.Now < stop ? 0x09 : 0x08), $"{cia.Now - underflow} from U");
                if (cia.Now >= stop)
                {
                    Assert.That(cia.Counter(timer), Is.EqualTo(Latch));
                }
            }
        }

        /// <summary>
        /// The one-shot bit cleared while the timer runs. Two clocks before the underflow and earlier the timer runs
        /// on; one clock before is too late and it stops (Lorenz; flipos).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="offset">
        /// Clocks from U to the write.
        /// </param>
        [Test]
        public void OneShotBit_ClearedBeforeTheUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part,
            [Values(TimerA, TimerB)] uint timer,
            [Range(-6, -1)] int offset)
        {
            const int Latch = 12;
            CiaTestChip cia = new CiaTestChip(part);
            cia.SetLatch(timer, Latch);
            cia.Write(ControlOf(timer), 0x19);
            long underflow = cia.Now + 3 + Latch;
            cia.RunTo(underflow + offset);
            cia.Write(ControlOf(timer), 0x01);
            bool stops = offset == -1;
            cia.RunTo(underflow);
            for (int since = 0; since < 50; since++)
            {
                Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(stops ? 0x00 : 0x01), $"run bit, U+{since}");
                Assert.That(cia.Counter(timer), Is.EqualTo(stops ? Latch : ValueAfter(since, Latch)), $"U+{since}");
                cia.Run(1);
            }
        }

        /// <summary>
        /// Written in the underflow clock itself, continuous mode comes too late: the timer has stopped (Lorenz;
        /// flipos). With the run bit 0 in the same write it stays so; with a 1 it is a new start in W, whose
        /// underflow is at W + 2 + n and not at the end of an unbroken period.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="run">
        /// Run bit written.
        /// </param>
        [Test]
        public void OneShotBit_ClearedInTheUnderflowClock([Values(TimerA, TimerB)] uint timer, [Values] bool run)
        {
            const int Latch = 12;
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(timer, Latch);
            cia.Write(ControlOf(timer), 0x19);
            cia.Run(3 + Latch);
            Assert.That(cia.Read(ControlOf(timer)), Is.EqualTo(0x08), "stopped in U");
            _ = cia.Read(Interrupt);
            cia.Write(ControlOf(timer), run ? 0x01 : 0x00);
            cia.Run(1 + Latch);
            Assert.That(cia.Peek(Interrupt), Is.Zero, "U + n + 1");
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(run ? FlagOf(timer) : 0), "U + n + 2");
        }
    }
}
