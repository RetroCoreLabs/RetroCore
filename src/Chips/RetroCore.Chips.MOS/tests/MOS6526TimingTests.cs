//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The clock in which things happen inside the first 6526. The data sheet does not give these
    /// delays. They are what the cia-timer, cia-int, dd0dtest, shiftregister and tod programs of the
    /// C64 test collection ask for, whose tables were recorded on real machines.
    /// A machine runs a clock of the chip first and does the CPU's access of that clock after it.
    /// </summary>
    [TestFixture]
    public class MOS6526TimingTests
    {
        private const uint TimerALow = 0x04;
        private const uint TimerAHigh = 0x05;
        private const uint TimerBLow = 0x06;
        private const uint TimerBHigh = 0x07;
        private const uint Tenths = 0x08;
        private const uint Seconds = 0x09;
        private const uint Minutes = 0x0A;
        private const uint Hours = 0x0B;
        private const uint SerialData = 0x0C;
        private const uint InterruptControl = 0x0D;
        private const uint ControlA = 0x0E;
        private const uint ControlB = 0x0F;

        private MOS6526 _cia = null!;
        private bool _line;

        /// <summary>A chip after reset, with its interrupt line watched.</summary>
        [SetUp]
        public void NewChip()
        {
            _cia = new MOS6526("CIA-Test");
            _cia.SetAddressRange(0x0000, 0x000F);
            _cia.Reset();
            _line = false;
            _cia.OnInterruptChanged += level => _line = level;
        }

        private void Clocks(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _cia.Tick();
            }
        }

        // Clocks until timer A or B shows its flag; the flag is looked at without clearing it.
        private void ClocksUntilFlag(byte flag)
        {
            for (int i = 0; i < 1000; i++)
            {
                _cia.Tick();
                if ((_cia.PeekByte(InterruptControl) & flag) != 0)
                {
                    return;
                }
            }
            Assert.Fail("the flag never came");
        }

        private void StartTimer(uint low, uint control, byte latch, byte value)
        {
            _cia.WriteByte(low, latch);
            _cia.WriteByte(low + 1, 0);
            _cia.WriteByte(control, value);
        }

        /// <summary>A started timer first counts in the third clock after the write.</summary>
        [Test]
        public void Timer_Started_CountsFromTheThirdClock()
        {
            StartTimer(TimerALow, ControlA, 10, 0x01);
            byte[] expected = { 10, 10, 9, 8 };
            for (int i = 0; i < expected.Length; i++)
            {
                Clocks(1);
                Assert.That(_cia.ReadByte(TimerALow), Is.EqualTo(expected[i]), $"clock {i + 1}");
            }
        }

        /// <summary>A stopped timer counts for two more clocks.</summary>
        [Test]
        public void Timer_Stopped_CountsTwoMoreClocks()
        {
            StartTimer(TimerALow, ControlA, 100, 0x01);
            Clocks(10);
            byte atStop = _cia.ReadByte(TimerALow);
            _cia.WriteByte(ControlA, 0x00);
            Clocks(10);
            Assert.That(_cia.ReadByte(TimerALow), Is.EqualTo(atStop - 2));
        }

        /// <summary>The counter goes 1, latch, latch: the zero is never seen, and the period is latch + 1.</summary>
        [Test]
        public void Timer_RunningOut_ShowsTheLatchForTwoClocks()
        {
            StartTimer(TimerALow, ControlA, 3, 0x01);
            byte[] expected = { 3, 3, 2, 1, 3, 3, 2, 1, 3, 3 };
            for (int i = 0; i < expected.Length; i++)
            {
                Clocks(1);
                Assert.That(_cia.ReadByte(TimerALow), Is.EqualTo(expected[i]), $"clock {i + 1}");
            }
        }

        /// <summary>The source shows one clock before the line is pulled.</summary>
        [Test]
        public void Interrupt_FollowsItsSourceByOneClock()
        {
            _cia.WriteByte(InterruptControl, 0x81);
            StartTimer(TimerALow, ControlA, 5, 0x09);
            ClocksUntilFlag(0x01);
            Assert.That(_line, Is.False, "clock of the underflow");
            Clocks(1);
            Assert.That(_line, Is.True, "one clock later");
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(0x81));
        }

        /// <summary>Reading the register in the clock of the underflow takes the interrupt away.</summary>
        [Test]
        public void Interrupt_ReadInTheClockOfItsSource_NeverPullsTheLine()
        {
            _cia.WriteByte(InterruptControl, 0x81);
            StartTimer(TimerALow, ControlA, 5, 0x09);
            ClocksUntilFlag(0x01);
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(0x01), "source without bit 7");
            Clocks(20);
            Assert.That(_line, Is.False);
        }

        /// <summary>Reading the register lets the line go at once, not one clock later.</summary>
        [Test]
        public void Interrupt_Read_ReleasesTheLineAtOnce()
        {
            _cia.WriteByte(InterruptControl, 0x81);
            StartTimer(TimerALow, ControlA, 5, 0x09);
            ClocksUntilFlag(0x01);
            Clocks(1);
            Assert.That(_line, Is.True);
            _cia.ReadByte(InterruptControl);
            Assert.That(_line, Is.False);
        }

        /// <summary>
        /// The timer B fault of the first 6526: a read in the clock before the underflow hides bit 1
        /// from the next read, but the interrupt still comes.
        /// </summary>
        /// <param name="early">Clocks between the read and the underflow.</param>
        /// <param name="expected">What the read after the interrupt gives.</param>
        [TestCase(1, 0x80)]
        [TestCase(2, 0x82)]
        public void TimerB_RunningOutRightAfterARead_IsNotShown(int early, int expected)
        {
            // With a latch of 5 the underflow comes in clock 7 after the start.
            _cia.WriteByte(InterruptControl, 0x82);
            StartTimer(TimerBLow, ControlB, 5, 0x09);
            Clocks(7 - early);
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(0), "nothing yet");
            Clocks(early + 1);
            Assert.That(_line, Is.True);
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(expected));
        }

        /// <summary>Letting a waiting source through pulls the line one clock later.</summary>
        [Test]
        public void Interrupt_MaskOpenedLater_PullsTheLine()
        {
            StartTimer(TimerALow, ControlA, 5, 0x09);
            Clocks(20);
            Assert.That(_line, Is.False);
            _cia.WriteByte(InterruptControl, 0x81);
            Clocks(2);
            Assert.That(_line, Is.True);
        }

        /// <summary>
        /// The mask taken away in the very clock a flag comes is too late to hold the interrupt back: the
        /// cia-icr-test2 (timer A) and cia-int (timer B) programs of the C64 test collection, on real chips.
        /// </summary>
        /// <param name="low">The timer's low latch register.</param>
        /// <param name="control">Its control register.</param>
        /// <param name="source">Its bit in the interrupt register.</param>
        [TestCase(TimerALow, ControlA, (byte)1)]
        [TestCase(TimerBLow, ControlB, (byte)2)]
        public void Interrupt_MaskTakenAwayAsTheFlagComes_StillPullsTheLine(uint low, uint control, byte source)
        {
            _cia.WriteByte(InterruptControl, (byte)(0x80 | source));
            StartTimer(low, control, 5, 0x09);
            ClocksUntilFlag(source);
            _cia.WriteByte(InterruptControl, 0x7F);
            Clocks(1);
            Assert.That(_line, Is.True);
        }

        /// <summary>
        /// As the second of two writes in a row, as INC $DD0D,X does them, it does hold the interrupt back: test 11
        /// of the dd0dtest program of the C64 test collection.
        /// </summary>
        [Test]
        public void Interrupt_MaskTakenAwayByTheSecondOfTwoWrites_HoldsTheLine()
        {
            _cia.WriteByte(InterruptControl, 0x81);
            StartTimer(TimerALow, ControlA, 5, 0x09);
            Clocks(6);
            _cia.WriteByte(InterruptControl, 0x00);
            Clocks(1);
            Assert.That(_cia.PeekByte(InterruptControl), Is.EqualTo(0x01), "the flag comes in this clock");
            _cia.WriteByte(InterruptControl, 0x01);
            Clocks(5);
            Assert.That(_line, Is.False);
        }

        /// <summary>
        /// A source that waits and is let through pulls the line in the second clock after the write, not in the
        /// first (the imr program of the C64 test collection).
        /// </summary>
        [Test]
        public void Interrupt_MaskOpenedLater_PullsTheLineInTheSecondClock()
        {
            StartTimer(TimerALow, ControlA, 5, 0x09);
            Clocks(20);
            _cia.WriteByte(InterruptControl, 0x81);
            Clocks(1);
            Assert.That(_line, Is.False);
            Clocks(1);
            Assert.That(_line, Is.True);
        }

        /// <summary>
        /// A latch byte written in the clock in which the timer runs out gets into the counter too (the cia1ta
        /// program of the C64 test collection). One clock later it waits for the next reload.
        /// </summary>
        /// <param name="late">Clocks after the reload at which the latch is written.</param>
        /// <param name="expected">What the counter shows then.</param>
        [TestCase(0, 20)]
        [TestCase(1, 5)]
        public void Timer_LatchWrittenAsItRunsOut_GoesIntoTheCounter(int late, int expected)
        {
            StartTimer(TimerALow, ControlA, 5, 0x01);
            ClocksUntilFlag(1);
            Clocks(late);
            _cia.WriteByte(TimerALow, 20);
            Assert.That(_cia.ReadByte(TimerALow), Is.EqualTo(expected));
        }

        /// <summary>
        /// One-shot mode switched off is still felt in the next clock, not in the one after it (the flipos program
        /// of the C64 test collection).
        /// </summary>
        /// <param name="early">Clocks between the write and the clock in which the timer runs out.</param>
        /// <param name="runs">Whether the timer goes on.</param>
        [TestCase(1, false)]
        [TestCase(2, true)]
        public void Timer_OneShotSwitchedOffJustBeforeItRunsOut(int early, bool runs)
        {
            // With a latch of 5 the timer runs out in clock 7 after the start.
            StartTimer(TimerALow, ControlA, 5, 0x09);
            Clocks(7 - early);
            _cia.WriteByte(ControlA, 0x01);
            Clocks(early + 1);
            Assert.That((_cia.ReadByte(ControlA) & 1) != 0, Is.EqualTo(runs));
        }

        /// <summary>
        /// Two reads one clock apart, the first in the clock of the flag: the flag alone, and then bit 7 alone. No
        /// interrupt (the INC $DD0D,X of the dd0dtest program).
        /// </summary>
        [Test]
        public void Interrupt_ReadTwiceFromTheClockOfTheFlag_ShowsBitSevenLate()
        {
            _cia.WriteByte(InterruptControl, 0x81);
            StartTimer(TimerALow, ControlA, 5, 0x09);
            ClocksUntilFlag(1);
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(0x01));
            Clocks(1);
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(0x80));
            Clocks(1);
            Assert.That(_cia.ReadByte(InterruptControl), Is.EqualTo(0x00));
            Assert.That(_line, Is.False);
        }

        /// <summary>
        /// A timer with a zero in the latch runs out in every clock. A latch value written then is counted down one
        /// clock sooner than after an ordinary reload: 13 is left of 20 after 8 clocks (the reload0b program of the
        /// C64 test collection).
        /// </summary>
        [Test]
        public void Timer_ZeroInTheLatch_CountsTheNextValueWithoutAWait()
        {
            StartTimer(TimerALow, ControlA, 0, 0x11);
            Clocks(12);
            _cia.WriteByte(TimerALow, 20);
            Clocks(8);
            Assert.That(_cia.ReadByte(TimerALow), Is.EqualTo(13));
        }

        /// <summary>
        /// Two bytes written one after the other leave without a gap: 16 bits, the interrupt of the
        /// first one as its last bit begins.
        /// </summary>
        [Test]
        public void Serial_SecondByteWaiting_FollowsWithoutAGap()
        {
            List<int> falls = new List<int>();
            int clock = 0;
            _cia.OnCntOutput += level =>
            {
                if (!level)
                {
                    falls.Add(clock);
                }
            };
            StartTimer(TimerALow, ControlA, 9, 0x41);
            _cia.WriteByte(SerialData, 0x12);
            Clocks(3);
            _cia.WriteByte(SerialData, 0x34);
            for (clock = 0; clock < 1000; clock++)
            {
                _cia.Tick();
            }
            Assert.That(falls, Has.Count.EqualTo(16));
            for (int i = 1; i < falls.Count; i++)
            {
                Assert.That(falls[i] - falls[i - 1], Is.EqualTo(20), $"bit {i + 1}: two timer periods");
            }
        }

        /// <summary>The serial interrupt comes with the last bit, before CNT has gone high for it.</summary>
        [Test]
        public void Serial_Interrupt_ComesAsTheLastBitBegins()
        {
            int rises = 0;
            _cia.OnCntOutput += level => rises += level ? 1 : 0;
            StartTimer(TimerALow, ControlA, 9, 0x41);
            _cia.WriteByte(SerialData, 0xFF);
            ClocksUntilFlag(0x08);
            Assert.That(rises, Is.EqualTo(7));
        }

        /// <summary>CRA bit 7 says how many mains pulses make a tenth: five when set, six when not.</summary>
        /// <param name="control">CRA value.</param>
        /// <param name="pulses">Pulses to the first tenth.</param>
        [TestCase(0x80, 5)]
        [TestCase(0x00, 6)]
        public void Tod_CountsFiveOrSixPulsesToATenth(int control, int pulses)
        {
            _cia.SetTodPinRate(1000, 50);   // a pulse every 20 clocks
            _cia.WriteByte(ControlA, (byte)control);
            _cia.WriteByte(Tenths, 0);
            Clocks(pulses * 20 - 1);
            Assert.That(_cia.ReadByte(Tenths), Is.EqualTo(0));
            Clocks(1);
            Assert.That(_cia.ReadByte(Tenths), Is.EqualTo(1));
        }

        /// <summary>Writing hour 12 to the clock turns the AM/PM flag over; the alarm keeps it.</summary>
        [Test]
        public void Tod_WritingTwelveToTheClock_TurnsAmPmOver()
        {
            _cia.WriteByte(Hours, 0x12);
            Assert.That(_cia.ReadByte(Hours), Is.EqualTo(0x92));
        }

        /// <summary>A second read of the hours keeps the time of the first until the tenths are read.</summary>
        [Test]
        public void Tod_HoursReadTwice_KeepsTheFirstTime()
        {
            _cia.SetTodCyclesPerTenth(1);
            SetTime(0x01, 0x59, 0x59, 0x09);
            Assert.That(_cia.ReadByte(Hours), Is.EqualTo(0x01));
            Clocks(1);
            Assert.That(_cia.ReadByte(Hours), Is.EqualTo(0x01), "still the latched time");
            _cia.ReadByte(Tenths);
            Assert.That(_cia.ReadByte(Hours), Is.EqualTo(0x02));
        }

        /// <summary>The alarm is compared on a write too, not only when the clock moves on: once in four clocks.</summary>
        [Test]
        public void Tod_TimeSetToTheAlarm_InterruptsWithinFourClocks()
        {
            _cia.WriteByte(ControlB, 0x80);
            SetTime(0x03, 0x04, 0x05, 0x06);
            _cia.WriteByte(ControlB, 0x00);
            SetTime(0x03, 0x04, 0x05, 0x06);
            Clocks(5);
            Assert.That(_cia.ReadByte(InterruptControl) & 0x04, Is.EqualTo(0x04));
        }

        /// <summary>A digit written past its last value counts on until it wraps, with no carry.</summary>
        [Test]
        public void Tod_DigitPastItsLastValue_CountsOnAndWraps()
        {
            _cia.SetTodCyclesPerTenth(1);
            SetTime(0x01, 0x00, 0x00, 0x0F);
            Clocks(1);
            Assert.That(_cia.ReadByte(Tenths), Is.EqualTo(0));
            Assert.That(_cia.ReadByte(Seconds), Is.EqualTo(0));
        }

        private void SetTime(byte hours, byte minutes, byte seconds, byte tenths)
        {
            _cia.WriteByte(Hours, hours);
            _cia.WriteByte(Minutes, minutes);
            _cia.WriteByte(Seconds, seconds);
            _cia.WriteByte(Tenths, tenths);
        }
    }
}
