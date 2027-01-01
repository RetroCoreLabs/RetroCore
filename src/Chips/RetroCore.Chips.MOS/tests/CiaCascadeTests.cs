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
    /// Timer B counting the underflows of timer A. Sources: MOS 6526 data sheet, sections Interval timers and
    /// Control registers; the cia1tab program of the C64 test programs, whose table was recorded on a real C64.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaCascadeTests
    {
        // The recording: both timers with latch 2, PB6 in pulse and PB7 in toggle mode, mask $02. A column is a clock.
        private static readonly int[] s_timerA = { 1, 2, 2, 1, 2, 2, 1, 2, 2, 1, 2, 2 };
        private static readonly int[] s_timerB = { 2, 2, 2, 1, 1, 1, 0, 0, 2, 2, 2, 2 };
        private static readonly int[] s_portB = { 0x80, 0xC0, 0x80, 0x80, 0xC0, 0x80, 0x80, 0xC0, 0x00, 0x00, 0x40, 0x00 };
        private static readonly int[] s_interrupt = { 0x00, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x03, 0x83, 0x83, 0x83 };

        /// <summary>
        /// The recorded table of cia1tab, one clock per case, each read on a chip of its own: reading register D
        /// clears it, and the recording was made with one read per run.
        /// </summary>
        /// <param name="clock">
        /// Column of the table.
        /// </param>
        [Test]
        public void RecordedTable_BothTimersWithLatchTwo([Range(0, 11)] int clock)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(Interrupt, 0x82);
            cia.SetLatch(TimerA, 2);
            cia.SetLatch(TimerB, 2);
            cia.Write(ControlB, 0x47);
            cia.Run(Settle);
            cia.Write(ControlA, 0x03);

            // Timer A starts from 2 in W, so it shows its 1 in W+3, the first column.
            cia.Run(3 + clock);
            Assert.That(cia.Counter(TimerA), Is.EqualTo(s_timerA[clock]), "timer A");
            Assert.That(cia.Counter(TimerB), Is.EqualTo(s_timerB[clock]), "timer B");
            Assert.That(cia.Read(PortB) & 0xC0, Is.EqualTo(s_portB[clock]), "port B");
            Assert.That(cia.Read(Interrupt), Is.EqualTo(s_interrupt[clock]), "register D");
        }

        /// <summary>
        /// Every pair of small latches, clock by clock. Timer B shows a count two clocks after the underflow of timer
        /// A. When it stands at 0, the next underflow loads it, and it shows its latch and its flag one clock after
        /// that underflow (cia1tab).
        /// </summary>
        /// <param name="source">
        /// Bits 5 and 6 of control B: $40 every underflow, $60 while CNT is high, which it is.
        /// </param>
        /// <param name="latchB">
        /// Latch of timer B.
        /// </param>
        [Test]
        public void TimerB_CountsUnderflowsOfTimerA([Values(0x40, 0x60)] int source, [Range(0, 6)] int latchB)
        {
            for (int latchA = 1; latchA <= 20; latchA++)
            {
                CiaTestChip cia = new CiaTestChip();
                cia.Chip.SetCntInput(true);
                cia.SetLatch(TimerA, latchA);
                cia.SetLatch(TimerB, latchB);
                cia.Write(ControlB, 0x01 | source);
                cia.Run(Settle);
                cia.Write(ControlA, 0x11);
                long nextUnderflow = cia.Now + 3 + latchA;

                int value = latchB;
                int next = latchB;
                long changes = long.MaxValue;
                long flagAt = long.MaxValue;
                for (int i = 0; i < 4 * (latchA + 1) * (latchB + 2); i++)
                {
                    cia.Run(1);
                    if (cia.Now == changes)
                    {
                        value = next;
                    }
                    Assert.That(cia.Counter(TimerB), Is.EqualTo(value), $"latches {latchA} and {latchB}, clock {i + 1}");
                    bool flag = (cia.Peek(Interrupt) & FromTimerB) != 0;
                    Assert.That(flag, Is.EqualTo(cia.Now >= flagAt), $"flag, latches {latchA} and {latchB}, clock {i + 1}");
                    if (cia.Now == nextUnderflow)
                    {
                        nextUnderflow += latchA + 1;
                        if (next == 0)
                        {
                            next = latchB;
                            changes = cia.Now + 1;
                            flagAt = Math.Min(flagAt, changes);
                        }
                        else
                        {
                            next--;
                            changes = cia.Now + 2;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Both together are one long timer: the flag of timer B comes after (latch A + 1) x (latch B + 1) counts, the
        /// first one counted from the start of timer A (data sheet, Interval timers).
        /// </summary>
        /// <param name="latchA">
        /// Latch of timer A.
        /// </param>
        /// <param name="latchB">
        /// Latch of timer B.
        /// </param>
        [TestCase(1, 0x0123)]
        [TestCase(99, 0x0100)]
        [TestCase(0x0101, 0x00FF)]
        [TestCase(4, 0xFFFF)]
        public void LongPeriods(int latchA, int latchB)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, latchA);
            cia.SetLatch(TimerB, latchB);
            cia.Write(ControlB, 0x41);
            cia.Run(Settle);
            cia.Write(ControlA, 0x11);
            long period = (long)(latchA + 1) * (latchB + 1);
            long flag = cia.Now + 2 + period + 1;
            for (int round = 0; round < 2; round++)
            {
                cia.RunTo(flag - 1);
                Assert.That(cia.Read(Interrupt) & FromTimerB, Is.Zero, $"round {round}, one clock early");
                cia.Run(1);
                // Looked at and not read: the clock before was read, which hides timer B on the first 6526.
                cia.Run(2);
                flag += period;
                Assert.That(cia.Counter(TimerB), Is.EqualTo(latchB));
            }
        }

        /// <summary>
        /// The flag of a long period, seen without a read before it.
        /// </summary>
        /// <param name="latchA">
        /// Latch of timer A.
        /// </param>
        /// <param name="latchB">
        /// Latch of timer B.
        /// </param>
        [TestCase(9, 0x0123)]
        [TestCase(2, 0x1000)]
        public void LongPeriods_TheFlagComesInItsClock(int latchA, int latchB)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, latchA);
            cia.SetLatch(TimerB, latchB);
            cia.Write(ControlB, 0x49);
            cia.Run(Settle);
            cia.Write(ControlA, 0x11);
            cia.Run(2 + (latchA + 1) * (latchB + 1));
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromTimerA));
            Assert.That(cia.Read(ControlB) & 1, Is.EqualTo(1));
            cia.Run(1);
            Assert.That(cia.Peek(Interrupt), Is.EqualTo(FromTimerA | FromTimerB));
            Assert.That(cia.Read(ControlB) & 1, Is.Zero, "one-shot has stopped it");
        }

        /// <summary>
        /// Timer A in one-shot mode gives timer B one count.
        /// </summary>
        [Test]
        public void OneShotTimerA_GivesOneCount()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, 5);
            cia.SetLatch(TimerB, 100);
            cia.Write(ControlB, 0x41);
            for (int run = 1; run <= 10; run++)
            {
                cia.Write(ControlA, 0x19);
                cia.Run(60);
                Assert.That(cia.Counter(TimerB), Is.EqualTo(100 - run));
            }
        }

        /// <summary>
        /// A timer B that does not run takes no counts.
        /// </summary>
        [Test]
        public void StoppedTimerB_DoesNotCount()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.SetLatch(TimerA, 5);
            cia.SetLatch(TimerB, 100);
            cia.Write(ControlB, 0x40);
            cia.Write(ControlA, 0x11);
            cia.Run(200);
            Assert.That(cia.Counter(TimerB), Is.EqualTo(100));
        }
    }
}
