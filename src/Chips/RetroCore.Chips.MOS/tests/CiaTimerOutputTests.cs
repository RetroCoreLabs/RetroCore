//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The timers on PB6 and PB7. Sources: MOS 6526 data sheet, sections PB on/off and Toggle/pulse; W.
    /// Lorenz, A Software Model of the CIA6526 (toggle level, latch 0); the cia1pb6, cia1pb7 and pb6pb7
    /// programs of the C64 test programs, checked on real machines.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaTimerOutputTests
    {
        private static int PinOf(uint timer) => timer == TimerA ? 0x40 : 0x80;

        private static bool Pin(CiaTestChip cia, uint timer) => (cia.Read(PortB) & PinOf(timer)) != 0;

        // Load and start in this clock; the first underflow is latch + 3 clocks away.
        private static long Start(CiaTestChip cia, uint timer, int latch, int control)
        {
            cia.SetLatch(timer, latch);
            cia.Write(ControlOf(timer), control | 0x11);
            return cia.Now + 3 + latch;
        }

        /// <summary>
        /// Control bit 1 puts the timer on its pin whatever the direction and latch bits say, and leaves the other
        /// pins and both registers alone (data sheet, PB on/off). All latch and direction values, with the timer
        /// output low (pulse) and high (toggle, after a start).
        /// </summary>
        /// <param name="controlA">
        /// Control A.
        /// </param>
        /// <param name="controlB">
        /// Control B.
        /// </param>
        /// <param name="timerPins">
        /// The pins the timers have.
        /// </param>
        /// <param name="levels">
        /// What the timers put there.
        /// </param>
        [TestCase(0x02, 0x00, 0x40, 0x00)]
        [TestCase(0x00, 0x02, 0x80, 0x00)]
        [TestCase(0x02, 0x02, 0xC0, 0x00)]
        [TestCase(0x07, 0x00, 0x40, 0x40)]
        [TestCase(0x00, 0x07, 0x80, 0x80)]
        [TestCase(0x07, 0x02, 0xC0, 0x40)]
        [TestCase(0x02, 0x07, 0xC0, 0x80)]
        [TestCase(0x07, 0x07, 0xC0, 0xC0)]
        public void TimerPins_DoNotDependOnLatchAndDirection(int controlA, int controlB, int timerPins, int levels)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(ControlA, controlA);
            cia.Write(ControlB, controlB);
            cia.Run(4);
            for (int direction = 0; direction < 256; direction++)
            {
                cia.Write(DirectionB, direction);
                for (int latch = 0; latch < 256; latch++)
                {
                    cia.Write(PortB, latch);
                    int expected = (((latch | ~direction) & ~timerPins) | levels) & 0xFF;
                    int pins = cia.Read(PortB);
                    if (pins != expected)
                    {
                        Assert.That(pins, Is.EqualTo(expected), $"latch ${latch:X2} direction ${direction:X2}");
                    }
                }
                Assert.That(cia.Read(DirectionB), Is.EqualTo(direction), "the direction register keeps its value");
            }
            cia.Write(DirectionB, 0xFF);
            cia.Write(PortB, 0x96);
            cia.Write(ControlA, 0);
            cia.Write(ControlB, 0);
            cia.Run(4);
            Assert.That(cia.Read(PortB), Is.EqualTo(0x96), "the latch bits come back");
        }

        /// <summary>
        /// Port A never shows a timer.
        /// </summary>
        [Test]
        public void PortA_HasNoTimerOutput()
        {
            CiaTestChip cia = new CiaTestChip();
            _ = Start(cia, TimerA, 2, 0x06);
            _ = Start(cia, TimerB, 3, 0x02);
            for (int i = 0; i < 40; i++)
            {
                cia.Run(1);
                Assert.That(cia.Read(PortA), Is.EqualTo(0xFF));
            }
        }

        /// <summary>
        /// Pulse mode: low, and high for exactly one clock at each underflow, the clock in which the counter has
        /// its latch value back (data sheet, Toggle/pulse; cia1pb6, cia1pb7).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Pulse_IsHighForTheClockOfTheUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            for (int latch = 1; latch <= 40; latch++)
            {
                CiaTestChip cia = new CiaTestChip(part);
                long underflow = Start(cia, timer, latch, 0x02);
                for (int i = 0; i < 4 * (latch + 5); i++)
                {
                    cia.Run(1);
                    long since = cia.Now - underflow;
                    bool expected = since >= 0 && since % (latch + 1) == 0;
                    Assert.That(Pin(cia, timer), Is.EqualTo(expected), $"latch {latch}, {since} clocks from the first underflow");
                }
            }
        }

        /// <summary>
        /// Toggle mode: starting gives high, every underflow turns the level over, the first one to low
        /// (data sheet, Toggle/pulse; cia1pb6, cia1pb7).
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Toggle_StartsHigh_AndTurnsAtEachUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            for (int latch = 1; latch <= 40; latch++)
            {
                CiaTestChip cia = new CiaTestChip(part);
                long underflow = Start(cia, timer, latch, 0x06);
                for (int i = 0; i < 5 * (latch + 5); i++)
                {
                    cia.Run(1);
                    long since = cia.Now - underflow;
                    bool expected = since < 0 || since / (latch + 1) % 2 == 1;
                    Assert.That(Pin(cia, timer), Is.EqualTo(expected), $"latch {latch}, {since} clocks from the first underflow");
                }
            }
        }

        /// <summary>
        /// Latch 0 underflows in every clock (Lorenz). In toggle mode the pin changes in every clock, in pulse mode it
        /// stays high.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="toggle">
        /// Toggle mode.
        /// </param>
        [Test]
        public void LatchZero_ChangesEveryClock_OrStaysHigh(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer, [Values] bool toggle)
        {
            CiaTestChip cia = new CiaTestChip(part);
            _ = Start(cia, timer, 0, toggle ? 0x06 : 0x02);
            cia.Run(3);
            bool level = Pin(cia, timer);
            Assert.That(level || toggle, Is.True, "the first pulse");
            for (int i = 0; i < 50; i++)
            {
                cia.Run(1);
                level = toggle ? !level : level;
                Assert.That(Pin(cia, timer), Is.EqualTo(level), $"W+{i + 4}");
            }
        }

        /// <summary>
        /// The toggle level turns over at every underflow also while bits 1 and 2 are 0; it shows when they are set
        /// later (Lorenz; cia1pb6).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="underflows">
        /// Underflows that nobody sees.
        /// </param>
        [Test]
        public void Toggle_GoesOnUnseen([Values(TimerA, TimerB)] uint timer, [Range(0, 5)] int underflows)
        {
            CiaTestChip cia = new CiaTestChip();
            long underflow = Start(cia, timer, 19, 0x00);
            cia.RunTo(underflow + underflows * 20 - 10);
            cia.Write(ControlOf(timer), 0x07);
            Assert.That(Pin(cia, timer), Is.EqualTo(underflows % 2 == 0));
            cia.Run(20);
            Assert.That(Pin(cia, timer), Is.EqualTo(underflows % 2 == 1), "and on from there");
        }

        /// <summary>
        /// A write that is not a change of the run bit from 0 to 1 leaves the toggle level: run again while
        /// running, a load, a change of bits 1 and 2, stopping (data sheet, Toggle/pulse; Lorenz).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="first">
        /// What is written.
        /// </param>
        [Test]
        public void Toggle_OnlyAStartSetsIt([Values(TimerA, TimerB)] uint timer, [Values(0x07, 0x17, 0x01, 0x03, 0x05, 0x06, 0x16, 0x00)] int first)
        {
            CiaTestChip cia = new CiaTestChip();
            long underflow = Start(cia, timer, 49, 0x06);
            cia.RunTo(underflow + 5);
            Assert.That(Pin(cia, timer), Is.False, "after one underflow");
            cia.Write(ControlOf(timer), first);
            cia.Run(4);
            cia.Write(ControlOf(timer), 0x06 | (first & 1));
            Assert.That(Pin(cia, timer), Is.False, "still low");

            // A start brings it back to high.
            cia.Write(ControlOf(timer), 0x06);
            cia.Write(ControlOf(timer), 0x07);
            Assert.That(Pin(cia, timer), Is.True, "started again");
        }

        /// <summary>
        /// A reset makes the toggle level low (data sheet, Reset).
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void Toggle_IsLowAfterAReset([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Write(ControlOf(timer), 0x06);
            Assert.That(Pin(cia, timer), Is.False, "never started");
            cia.Write(ControlOf(timer), 0x07);
            Assert.That(Pin(cia, timer), Is.True);
            cia.Chip.Reset();
            cia.Write(ControlOf(timer), 0x06);
            Assert.That(Pin(cia, timer), Is.False);
        }

        /// <summary>
        /// A one-shot run gives one pulse, or one toggle to low, and the pin then stays.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        /// <param name="toggle">
        /// Toggle mode.
        /// </param>
        [Test]
        public void OneShot_GivesOneChange([Values(TimerA, TimerB)] uint timer, [Values] bool toggle)
        {
            CiaTestChip cia = new CiaTestChip();
            long underflow = Start(cia, timer, 7, toggle ? 0x0E : 0x0A);
            for (int i = 0; i < 60; i++)
            {
                cia.Run(1);
                bool expected = toggle ? cia.Now < underflow : cia.Now == underflow;
                Assert.That(Pin(cia, timer), Is.EqualTo(expected), $"{cia.Now - underflow} clocks from the underflow");
            }
        }

        /// <summary>
        /// The pin itself moves with the timer (data sheet, PB on/off), so what is connected to it must hear of it:
        /// one message for each change, in the clock of the underflow.
        /// </summary>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void ThePinItself_MovesWithTheTimer([Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = new CiaTestChip();
            List<long> falls = new List<long>();
            List<long> rises = new List<long>();
            long underflow = Start(cia, timer, 9, 0x06);
            bool level = true;
            cia.Chip.OnPortWrite += (port, value) =>
            {
                bool now = (value & PinOf(timer)) != 0;
                if (port == PortType.PORT_B && now != level)
                {
                    level = now;
                    (now ? rises : falls).Add(cia.Now);
                }
            };
            cia.RunTo(underflow + 35);
            Assert.That(falls, Is.EqualTo(new[] { underflow, underflow + 20 }));
            Assert.That(rises, Is.EqualTo(new[] { underflow + 10, underflow + 30 }));
        }
    }
}
