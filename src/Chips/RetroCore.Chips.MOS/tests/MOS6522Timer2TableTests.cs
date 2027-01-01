//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.VIA.MOS6522;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// Timer 2 of the 6522: counting clocks, counting low pulses on PB6, and as the clock of the shift
    /// register.
    /// </summary>
    /// <remarks>
    /// Counting clocks it runs like timer 1 up to the time-out in clock N+2, but has no latch to go
    /// back to: it counts on through all 65536 values, and gives one flag for each write of register
    /// 9. Sources: [R] Timer 2 One-Shot Mode, Timer 2 Pulse Counting Mode, Figures 17 to 19; [S] 4.2,
    /// 4.3, Figures 10 and 11; [D 15a to 15d, 21]; [T: via1, via5a, via9, via20, via21, PET timer 2
    /// recordings]. The marks are explained at <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522Timer2TableTests
    {
        private const int CountPulses = 0x20;

        private static MOS6522VIA NewChip(int auxiliary)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, auxiliary);
            return via;
        }

        /// <summary>
        /// Counter in a clock when timer 2 counts clocks.
        /// </summary>
        private static int Count(int value, int clock)
        {
            return clock == 0 ? value : (value - (clock - 1)) & 0xFFFF;
        }

        // ---- Counting clocks ---------------------------------------------------------------

        /// <summary>
        /// Counter and flag in each clock for 0 to 20, in every shift register mode in which timer 2
        /// does not clock the shift register, and with the bits of timer 1 and the port latches set.
        /// [R] Figure 18, [S] Figure 10, [T: via1, PET]; other shift modes [D 15b].
        /// </summary>
        /// <param name="auxiliary">
        /// Register 11.
        /// </param>
        [Test]
        public void Counter_AndFlag_ClockByClock([Values(0x00, 0x08, 0x0C, 0x18, 0x1C, 0xC3)] int auxiliary)
        {
            Comparison all = new Comparison();
            for (int value = 0; value <= 20; value++)
            {
                MOS6522VIA via = NewChip(auxiliary);
                ViaRig.StartTimer2(via, value);
                for (int clock = 1; clock < 300; clock++)
                {
                    via.Tick();
                    all.Same("N {0}, counter in clock {1}", Count(value, clock), ViaRig.Counter2(via), value, clock);
                    all.Same("N {0}, flag in clock {1}", clock >= value + 2 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), value, clock);
                }
            }

            all.AssertAllSame(21 * 299 * 2);
        }

        /// <summary>
        /// Large values, and on past the time-out through all 65536 values and zero once more: no
        /// second flag. [R] Timer 2 One-Shot Mode: one interrupt for each write of register 9.
        /// </summary>
        /// <param name="value">
        /// What is loaded.
        /// </param>
        [Test]
        public void OneFlag_AlsoAfterTheCounterPassesZeroAgain([Values(0, 1, 0xFF, 0x100, 0x1234, 0xFFFF)] int value)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(0x00);
            ViaRig.StartTimer2(via, value);
            for (int clock = 1; clock < value + 65536 + 20; clock++)
            {
                via.Tick();
                all.Same("counter in clock {0}", Count(value, clock), ViaRig.Counter2(via), clock);
                all.Same("flag in clock {0}", clock == value + 2 || clock == value + 3 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), clock);
                if (clock == value + 3)
                {
                    via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer2);
                }
            }

            all.AssertAllSame(65536);
        }

        /// <summary>
        /// Each counter byte read in each clock: it is the byte of that clock, the count goes on, a
        /// read of the low byte after the time-out clears the flag and one before it does not keep the
        /// flag away. The clock of the time-out is tested with the undocumented cases. [R] Figures 17
        /// and 18.
        /// </summary>
        /// <param name="register">
        /// Register 8 or 9.
        /// </param>
        [Test]
        public void ReadInEachClock([Values(ViaRig.Timer2Low, ViaRig.Timer2High)] uint register)
        {
            Comparison all = new Comparison();
            for (int value = 0; value <= 20; value++)
            {
                for (int readIn = 1; readIn < value + 10; readIn++)
                {
                    if (readIn == value + 2 && register == ViaRig.Timer2Low)
                    {
                        continue;
                    }

                    MOS6522VIA via = NewChip(0x00);
                    ViaRig.StartTimer2(via, value);
                    int flag = 0;
                    for (int clock = 1; clock < 50; clock++)
                    {
                        via.Tick();
                        flag = clock == value + 2 ? 1 : flag;
                        all.Same("N {0}, read in clock {1}: counter in clock {2}", Count(value, clock), ViaRig.Counter2(via), value, readIn, clock);
                        all.Same("N {0}, read in clock {1}: flag in clock {2}", flag, ViaRig.Flag(via, ViaRig.FlagTimer2), value, readIn, clock);
                        if (clock == readIn)
                        {
                            int count = Count(value, clock);
                            all.Same("N {0}, byte read in clock {1}", register == ViaRig.Timer2Low ? count & 0xFF : count >> 8, via.ReadByte(register), value, readIn);
                            flag = register == ViaRig.Timer2Low ? 0 : flag;
                        }
                    }
                }
            }

            all.AssertAllSame(10000);
        }

        /// <summary>
        /// Register 9 written in each clock starts the timer anew. Up to and including the clock that
        /// shows 0 the old count gives no flag. For the clock that shows $FFFF only the new count and
        /// its flag are checked. [R] Timer 1 Free-Run Mode (says it of all its timers), Figure 17;
        /// [D 15d]; [T: via5a].
        /// </summary>
        [Test]
        public void StartedAnewInEachClock()
        {
            const int second = 9;
            Comparison all = new Comparison();
            for (int value = 0; value <= 20; value++)
            {
                for (int writtenIn = 1; writtenIn < value + 10; writtenIn++)
                {
                    MOS6522VIA via = NewChip(0x00);
                    ViaRig.StartTimer2(via, value);
                    for (int clock = 1; clock <= writtenIn; clock++)
                    {
                        via.Tick();
                        if (clock == 1)
                        {
                            via.WriteByte(ViaRig.Timer2Low, second); // the latch only
                        }

                        all.Same("N {0}, counter in clock {1}", Count(value, clock), ViaRig.Counter2(via), value, clock);
                    }

                    all.Same("N {0}, flag in clock {1}", writtenIn >= value + 2 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), value, writtenIn);
                    via.WriteByte(ViaRig.Timer2High, 0);
                    for (int clock = 1; clock < 40; clock++)
                    {
                        via.Tick();
                        all.Same("N {0}, written in clock {1}: counter {2} clocks later", Count(second, clock), ViaRig.Counter2(via), value, writtenIn, clock);
                        if (writtenIn == value + 2 && clock < second + 2)
                        {
                            if (clock == 2)
                            {
                                via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer2);
                            }

                            if (clock <= 2)
                            {
                                continue;
                            }
                        }

                        all.Same("N {0}, written in clock {1}: flag {2} clocks later", clock >= second + 2 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), value, writtenIn, clock);
                    }
                }
            }

            all.AssertAllSame(10000);
        }

        /// <summary>
        /// Every access that has nothing to do with timer 2, in each clock around the time-out, and
        /// the write of its low latch: count and flag are the same as without it. [R] Figures 5 to 17.
        /// </summary>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        [Test]
        public void OtherAccessesInEachClock_ChangeNothing(
            [Values(0u, 1u, 2u, 3u, 4u, 5u, 6u, 7u, 8u, 10u, 11u, 12u, 13u, 14u, 15u)] uint register, [Values] bool isWrite)
        {
            if (register == ViaRig.Timer2Low && !isWrite)
            {
                register = ViaRig.Timer2High; // the read of register 8 clears the flag, tested above
            }

            Comparison all = new Comparison();
            byte[] values = register == ViaRig.Auxiliary ? new byte[] { 0x00, 0xDF }
                : register == ViaRig.Flags ? new byte[] { 0x00, 0xDF }
                : new byte[] { 0x00, 0xFF };
            for (int choice = 0; choice < 2; choice++)
            {
                for (int accessIn = 1; accessIn < 15; accessIn++)
                {
                    MOS6522VIA via = NewChip(0x00);
                    ViaRig.StartTimer2(via, 5);
                    for (int clock = 1; clock < 40; clock++)
                    {
                        via.Tick();
                        all.Same("access in clock {0}: counter in clock {1}", Count(5, clock), ViaRig.Counter2(via), accessIn, clock);
                        all.Same("access in clock {0}: flag in clock {1}", clock >= 7 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), accessIn, clock);
                        if (clock == accessIn && isWrite)
                        {
                            via.WriteByte(register, values[choice]);
                        }
                        else if (clock == accessIn)
                        {
                            via.ReadByte(register);
                        }
                    }
                }
            }

            all.AssertAllSame(1000);
        }

        /// <summary>
        /// Every low byte with another high byte: register 8 sets the latch only, register 9 loads
        /// both bytes. [R] Figure 17.
        /// </summary>
        [Test]
        public void Load_EveryByteValue()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(0x00);
            for (int low = 0; low < 256; low++)
            {
                int high = (low * 167) & 0xFF;
                int before = ViaRig.Counter2(via);
                ViaRig.Put(via, ViaRig.Timer2Low, low);
                int afterLatch = ViaRig.Counter2(via);
                all.Same("latch {0} does not reach the counter", (before - 1) & 0xFFFF, afterLatch, low);
                ViaRig.Put(via, ViaRig.Timer2High, high);
                all.Same("counter, low {0}", (high << 8) | low, ViaRig.Counter2(via), low);
                via.Tick();
            }

            all.AssertAllSame(512);
        }

        // ---- Counting pulses on PB6 --------------------------------------------------------

        /// <summary>
        /// For 0 to 20: each low pulse counts one down, clocks count nothing, the flag comes with
        /// pulse N + 1, and no later pulse gives a flag. [R] Timer 2 Pulse Counting Mode, Figure 19;
        /// N + 1: [S] 4.2, Figure 11, which corrects the data sheets.
        /// </summary>
        /// <param name="clocksBetween">
        /// Clocks between two pulses.
        /// </param>
        [Test]
        public void Pulses_CountDown_AndTheFlagComesAfterOneMoreThanN([Values(2, 3, 10)] int clocksBetween)
        {
            Comparison all = new Comparison();
            for (int value = 0; value <= 20; value++)
            {
                MOS6522VIA via = NewChip(CountPulses);
                ViaRig.Run(via, 2);
                ViaRig.StartTimer2(via, value);
                ViaRig.Run(via, 2);
                all.Same("N {0}, loaded", value, ViaRig.Counter2(via), value);
                for (int pulse = 1; pulse <= value + 6; pulse++)
                {
                    via.PulsePb6Negative();
                    ViaRig.Run(via, clocksBetween);
                    all.Same("N {0}, counter after pulse {1}", (value - pulse) & 0xFFFF, ViaRig.Counter2(via), value, pulse);
                    all.Same("N {0}, flag after pulse {1}", pulse == value + 1 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), value, pulse);
                    if (pulse == value + 1)
                    {
                        via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer2);
                    }
                }
            }

            all.AssertAllSame(500);
        }

        /// <summary>
        /// Register 9 written after each number of pulses loads, clears the flag and starts again as
        /// in the other mode. [R] Figure 17.
        /// </summary>
        [Test]
        public void Pulses_StartedAnewAfterEachPulse()
        {
            Comparison all = new Comparison();
            for (int pulsesBefore = 0; pulsesBefore <= 8; pulsesBefore++)
            {
                MOS6522VIA via = NewChip(CountPulses);
                ViaRig.Run(via, 2);
                ViaRig.StartTimer2(via, 4);
                ViaRig.Run(via, 2);
                for (int pulse = 1; pulse <= pulsesBefore; pulse++)
                {
                    via.PulsePb6Negative();
                    ViaRig.Run(via, 2);
                }

                all.Same("flag after {0} pulses", pulsesBefore >= 5 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), pulsesBefore);
                ViaRig.Put(via, ViaRig.Timer2High, 0);
                via.Tick();
                all.Same("{0} pulses, then loaded", 4, ViaRig.Counter2(via), pulsesBefore);
                for (int pulse = 1; pulse <= 7; pulse++)
                {
                    all.Same("{0} pulses, started anew, flag before pulse {1}", pulse > 5 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), pulsesBefore, pulse);
                    via.PulsePb6Negative();
                    ViaRig.Run(via, 2);
                }
            }

            all.AssertAllSame(9 * 9);
        }

        /// <summary>
        /// A pulse on PB6 counts nothing while timer 2 counts clocks. [R] Figure 12, bit 5.
        /// </summary>
        [Test]
        public void Pulses_WhileClocksAreCounted_ChangeNothing()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(0x00);
            ViaRig.StartTimer2(via, 30);
            for (int clock = 1; clock < 60; clock++)
            {
                via.Tick();
                all.Same("counter in clock {0}", Count(30, clock), ViaRig.Counter2(via), clock);
                all.Same("flag in clock {0}", clock >= 32 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), clock);
                via.PulsePb6Negative();
            }

            all.AssertAllSame(118);
        }

        /// <summary>
        /// The same with the level of the pin given by <see cref="MOS6522VIA.SetPortBInput"/>: a high
        /// level followed by a low one counts once, a level that stays counts nothing, the other seven
        /// pins count nothing. Two clocks for each level, the shortest that is allowed. [R] Timer 2
        /// Pulse Counting Mode, Figure 19; [S] 4.2; [D 21].
        /// </summary>
        [Test]
        public void Pb6Level_HighThenLow_CountsOnce()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(CountPulses);
            via.SetPortBInput(0xFF);
            ViaRig.Run(via, 2);
            ViaRig.StartTimer2(via, 10);
            ViaRig.Run(via, 2);
            for (int pulse = 1; pulse <= 15; pulse++)
            {
                via.SetPortBInput(0xBF);
                ViaRig.Run(via, 2);
                all.Same("counter after the low level of pulse {0}", (10 - pulse) & 0xFFFF, ViaRig.Counter2(via), pulse);
                via.SetPortBInput(0x00);
                ViaRig.Run(via, 5);
                all.Same("the pin stays low, pulse {0}", (10 - pulse) & 0xFFFF, ViaRig.Counter2(via), pulse);
                via.SetPortBInput(0xFF);
                ViaRig.Run(via, 2);
                all.Same("the pin goes high, pulse {0}", (10 - pulse) & 0xFFFF, ViaRig.Counter2(via), pulse);
                all.Same("flag after pulse {0}", pulse >= 11 ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), pulse);
            }

            all.AssertAllSame(60);
        }

        /// <summary>
        /// PB6 as an output: the level of the pin counts, whoever drives it, so writes of register 0
        /// can count. [D 21].
        /// </summary>
        [Test]
        public void Pb6AsOutput_IsCountedToo()
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(CountPulses);
            ViaRig.Put(via, ViaRig.PortB, 0x40);
            ViaRig.Put(via, ViaRig.DirectionB, 0x40);
            ViaRig.StartTimer2(via, 10);
            ViaRig.Run(via, 2);
            for (int pulse = 1; pulse <= 12; pulse++)
            {
                ViaRig.Put(via, ViaRig.PortB, 0x00);
                via.Tick();
                ViaRig.Put(via, ViaRig.PortB, 0x40);
                via.Tick();
                all.Same("counter after pulse {0}", (10 - pulse) & 0xFFFF, ViaRig.Counter2(via), pulse);
            }

            all.AssertAllSame(12);
        }

        /// <summary>
        /// Register 11 bit 5 changed again and again, after 1 to 7 clocks: written in a clock, the old
        /// choice still decides the count seen in the next clock and the new one those after it, both
        /// ways. No pulses come, so the counter moves only for clocks. [T: via9].
        /// </summary>
        [Test]
        public void ChoiceOfClocksOrPulses_ActsOneClockLate()
        {
            Comparison all = new Comparison();
            for (int start = 1; start <= 40; start++)
            {
                MOS6522VIA via = NewChip(0x00);
                ViaRig.StartTimer2(via, 0x2000);
                via.Tick();
                int count = 0x2000;
                bool isChosen = true;    // clocks are counted, as register 11 says now
                bool isActing = true;    // the same one clock ago
                int next = 2 + (start % 7);
                int number = start;
                for (int clock = 2; clock < 400; clock++)
                {
                    via.Tick();
                    count -= isActing ? 1 : 0;
                    isActing = isChosen;
                    all.Same("pattern {0}, counter in clock {1}", count, ViaRig.Counter2(via), start, clock);
                    if (clock == next)
                    {
                        isChosen = !isChosen;
                        via.WriteByte(ViaRig.Auxiliary, (byte)(isChosen ? 0x00 : CountPulses));
                        number = ((number * 13) + 5) & 0xFF;
                        next = clock + 1 + (number % 7);
                    }
                }
            }

            all.AssertAllSame(40 * 398);
        }

        // ---- As the clock of the shift register --------------------------------------------

        /// <summary>
        /// Shift modes 1, 4 and 5: the low byte shows 0, then $FF, then the low latch, again and
        /// again; the high byte goes down by one each time; the flag comes once, when all 16 bits pass
        /// zero. Low latch 0 to 20, high byte 0 to 5. [R] Figure 22, [S] 4.3, [T: via20, via21, PET
        /// mode 1 and 5 recordings], [D 15d].
        /// </summary>
        /// <param name="shiftMode">
        /// Shift register mode.
        /// </param>
        [Test]
        public void AsShiftClock_ClockByClock([Values(1, 4, 5)] int shiftMode)
        {
            Comparison all = new Comparison();
            for (int low = 0; low <= 20; low++)
            {
                for (int high = 0; high <= 5; high++)
                {
                    int turn = low + 2;
                    MOS6522VIA via = NewChip(shiftMode << 2);
                    ViaRig.StartTimer2(via, (high << 8) | low);
                    for (int clock = 1; clock < 200; clock++)
                    {
                        via.Tick();
                        int turns = (clock - 1) / turn;
                        int place = (clock - 1) % turn;
                        bool isPast = place == turn - 1;
                        int expected = (((high - turns - (isPast ? 1 : 0)) & 0xFF) << 8) | (isPast ? 0xFF : low - place);
                        all.Same("latch {0}, high {1}, counter in clock {2}", expected, ViaRig.Counter2(via), low, high, clock);
                        all.Same("latch {0}, high {1}, flag in clock {2}", clock >= (high + 1) * turn ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer2), low, high, clock);
                    }
                }
            }

            all.AssertAllSame(21 * 6 * 199 * 2);
        }

        /// <summary>
        /// The flag comes once for each write of register 9, also when the 16 bits pass zero again.
        /// [T: via20, via21], [D 15d].
        /// </summary>
        [Test]
        public void AsShiftClock_OneFlagForEachWrite([Values(1, 4, 5)] int shiftMode, [Values(0, 3)] int low)
        {
            Comparison all = new Comparison();
            MOS6522VIA via = NewChip(shiftMode << 2);
            ViaRig.StartTimer2(via, low);
            for (int clock = 1; clock < (257 * (low + 2)) + 20; clock++)
            {
                via.Tick();
                all.Same("flag in clock {0}", clock == low + 2 ? 1 : 0, clock == low + 3 ? 0 : ViaRig.Flag(via, ViaRig.FlagTimer2), clock);
                if (clock == low + 3)
                {
                    via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer2);
                }
            }

            all.AssertAllSame(500);
        }

        /// <summary>
        /// The low latch written in each clock is used from the next reload on; the count in progress
        /// is not disturbed. The clock that shows $FF is left out: whether that reload takes the new
        /// byte is written down for timer 1 only. [R] SR Mode 4.
        /// </summary>
        [Test]
        public void AsShiftClock_LatchWrittenInEachClock([Values(1, 4, 5)] int shiftMode)
        {
            const int newLatch = 4;
            Comparison all = new Comparison();
            for (int low = 0; low <= 20; low++)
            {
                for (int writtenIn = 1; writtenIn <= (2 * low) + 6; writtenIn++)
                {
                    if (writtenIn % (low + 2) == 0)
                    {
                        continue;
                    }

                    MOS6522VIA via = NewChip(shiftMode << 2);
                    ViaRig.StartTimer2(via, 0xFF00 | low);
                    int expected = low;
                    int latch = low;
                    for (int clock = 1; clock < 80; clock++)
                    {
                        via.Tick();
                        if (clock > 1)
                        {
                            expected = expected == 0 ? 0xFF : expected == 0xFF ? latch : expected - 1;
                        }

                        all.Same("latch {0}, written in clock {1}: low byte in clock {2}", expected, via.PeekByte(ViaRig.Timer2Low), low, writtenIn, clock);
                        if (clock == writtenIn)
                        {
                            via.WriteByte(ViaRig.Timer2Low, newLatch);
                            latch = newLatch;
                        }
                    }
                }
            }

            all.AssertAllSame(20000);
        }

        /// <summary>
        /// Register 9 written in each clock loads the low byte as well, so the turns start again from
        /// there. [D 15b].
        /// </summary>
        [Test]
        public void AsShiftClock_StartedAnewInEachClock([Values(1, 4, 5)] int shiftMode)
        {
            const int low = 5;
            Comparison all = new Comparison();
            for (int writtenIn = 1; writtenIn < 25; writtenIn++)
            {
                MOS6522VIA via = NewChip(shiftMode << 2);
                ViaRig.StartTimer2(via, 0x4000 | low);
                ViaRig.Run(via, writtenIn);
                via.WriteByte(ViaRig.Timer2High, 0x20);
                for (int clock = 1; clock < 40; clock++)
                {
                    via.Tick();
                    int place = (clock - 1) % (low + 2);
                    all.Same("written in clock {0}: low byte {1} clocks later", place == low + 1 ? 0xFF : low - place, via.PeekByte(ViaRig.Timer2Low), writtenIn, clock);
                }
            }

            all.AssertAllSame(24 * 39);
        }
    }
}
