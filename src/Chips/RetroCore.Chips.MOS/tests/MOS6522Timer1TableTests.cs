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
    /// Timer 1 of the 6522 clock by clock: what the counter shows, when the flag comes, and what an
    /// access does in each clock before, in and after the time-out.
    /// </summary>
    /// <remarks>
    /// Written in clock 0 with N, the counter shows N in clock 1, N-1 in clock 2, 0 in clock N+1 and
    /// $FFFF in clock N+2. The flag comes in the middle of that clock, N + 1.5 clocks after the
    /// counter was loaded. In clock N+3 the counter shows the latch, in both modes. Sources: [R]
    /// Figures 15 and 16, [S] 3.2.1, Figures 4 and 7, [D 16a to 16c], [T: via1 to via5, via3a, and
    /// recordings of a PET with latch 0, 1, 2 and $FF]. The marks are explained at
    /// <see cref="ViaRig"/>.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522Timer1TableTests
    {
        private const int OneShot = 0x00;
        private const int FreeRun = 0x40;
        private const int Never = int.MaxValue;

        private static MOS6522VIA NewChip(int mode)
        {
            MOS6522VIA via = ViaRig.NewChip();
            ViaRig.Put(via, ViaRig.Auxiliary, mode);
            return via;
        }

        /// <summary>
        /// Every clock of the first turns, for every first value and every latch from 0 to 20: the
        /// counter, and the flag, which comes in the clock that shows $FFFF and not before. The latch
        /// is changed in clock 1, so the first turn is from one value and the later ones from
        /// another. [R] Figures 15 and 16, [S] Figures 4 and 7, [D 16b], [T: via1, via2, PET].
        /// </summary>
        /// <param name="mode">
        /// One-shot or free run.
        /// </param>
        [Test]
        public void Counter_AndFlag_ClockByClock([Values(OneShot, FreeRun)] int mode)
        {
            Comparison all = new Comparison();
            int[] counter = new int[90];
            bool[] timeOut = new bool[90];
            for (int first = 0; first <= 20; first++)
            {
                for (int latch = 0; latch <= 20; latch++)
                {
                    MOS6522VIA via = NewChip(mode);
                    ViaRig.Timer1Course(first, latch, 1, latch, counter, timeOut);
                    ViaRig.StartTimer1(via, first);
                    int flag = 0;
                    for (int clock = 1; clock < counter.Length; clock++)
                    {
                        via.Tick();
                        flag |= timeOut[clock] ? 1 : 0;
                        all.Same("first {0}, latch {1}, counter in clock {2}", counter[clock], ViaRig.Counter1(via), first, latch, clock);
                        all.Same("first {0}, latch {1}, flag in clock {2}", flag, ViaRig.Flag(via, ViaRig.FlagTimer1), first, latch, clock);
                        if (clock == 1)
                        {
                            via.WriteByte(ViaRig.Timer1LatchLow, (byte)latch);
                        }
                    }
                }
            }

            all.AssertAllSame(21 * 21 * 89 * 2);
        }

        /// <summary>
        /// The same with values that use the high byte, over two whole turns. [R] Figures 15 and 16,
        /// [T: via1, via2].
        /// </summary>
        /// <param name="value">
        /// First value and latch.
        /// </param>
        /// <param name="mode">
        /// One-shot or free run.
        /// </param>
        [Test]
        public void Counter_AndFlag_WithLargeValues(
            [Values(0xFE, 0xFF, 0x100, 0x101, 0x1FF, 0x1234, 0x7FFF, 0x8000, 0xFFFE, 0xFFFF)] int value,
            [Values(OneShot, FreeRun)] int mode)
        {
            Comparison all = new Comparison();
            int[] counter = new int[(2 * (value + 2)) + 10];
            bool[] timeOut = new bool[counter.Length];
            ViaRig.Timer1Course(value, value, Never, 0, counter, timeOut);
            MOS6522VIA via = NewChip(mode);
            ViaRig.StartTimer1(via, value);
            int turns = 0;
            for (int clock = 1; clock < counter.Length; clock++)
            {
                via.Tick();
                bool isFlag = timeOut[clock] && (mode == FreeRun || turns == 0);
                turns += timeOut[clock] ? 1 : 0;
                all.Same("counter in clock {0}", counter[clock], ViaRig.Counter1(via), clock);
                all.Same("flag in clock {0}", isFlag ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer1), clock);
                if (isFlag)
                {
                    // In the clock after the flag, by a write that touches nothing else.
                    via.Tick();
                    clock++;
                    all.Same("counter in clock {0}", counter[clock], ViaRig.Counter1(via), clock);
                    via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer1);
                }
            }

            all.AssertAllSame(value);
            Assert.That(turns, Is.EqualTo(2), "time-outs seen");
        }

        /// <summary>
        /// Free run: one flag every latch + 2 clocks, for ever; one-shot: one flag for one write of
        /// register 5, and clearing it brings no second one. [R] Figure 16, [S] Figure 7; [M] p.7,
        /// [D 16b].
        /// </summary>
        /// <param name="mode">
        /// One-shot or free run.
        /// </param>
        [Test]
        public void FlagsOverManyTurns([Values(OneShot, FreeRun)] int mode)
        {
            Comparison all = new Comparison();
            for (int latch = 0; latch <= 20; latch++)
            {
                MOS6522VIA via = NewChip(mode);
                ViaRig.StartTimer1(via, latch);
                int turn = latch + 2;
                int flag = 0;
                for (int clock = 1; clock <= 30 * turn; clock++)
                {
                    via.Tick();
                    flag = clock % turn == 0 && (mode == FreeRun || clock == turn) ? 1 : flag;
                    all.Same("latch {0}, flag in clock {1}", flag, ViaRig.Flag(via, ViaRig.FlagTimer1), latch, clock);
                    if (clock % turn == 1)
                    {
                        via.ReadByte(ViaRig.Timer1Low); // clears it, one clock after the time-out
                        flag = 0;
                    }
                }
            }

            all.AssertAllSame(1000);
        }

        /// <summary>
        /// Reading a counter byte in each clock gives the byte of that clock and does not disturb the
        /// count. A read of the low byte before the time-out does not keep the flag away, a read after
        /// it clears the flag, a read of the high byte never does. The clock of the time-out itself is
        /// tested with the undocumented cases. [R] Figures 14 and 15, [T: via1, via2].
        /// </summary>
        [Test]
        public void ReadInEachClock([Values(OneShot, FreeRun)] int mode, [Values(ViaRig.Timer1Low, ViaRig.Timer1High, ViaRig.Timer1LatchLow, ViaRig.Timer1LatchHigh)] uint register)
        {
            Comparison all = new Comparison();
            int[] counter = new int[80];
            bool[] timeOut = new bool[80];
            for (int value = 0; value <= 20; value++)
            {
                ViaRig.Timer1Course(value, value, Never, 0, counter, timeOut);
                for (int readIn = 1; readIn < (2 * value) + 6; readIn++)
                {
                    if (timeOut[readIn] && register == ViaRig.Timer1Low)
                    {
                        continue;
                    }

                    MOS6522VIA via = NewChip(mode);
                    ViaRig.StartTimer1(via, value);
                    int flag = 0;
                    int turns = 0;
                    for (int clock = 1; clock < counter.Length; clock++)
                    {
                        via.Tick();
                        if (timeOut[clock])
                        {
                            flag = mode == FreeRun || turns == 0 ? 1 : flag;
                            turns++;
                        }

                        all.Same("N {0}, read in clock {1}: counter in clock {2}", counter[clock], ViaRig.Counter1(via), value, readIn, clock);
                        all.Same("N {0}, read in clock {1}: flag in clock {2}", flag, ViaRig.Flag(via, ViaRig.FlagTimer1), value, readIn, clock);
                        if (clock == readIn)
                        {
                            int read = via.ReadByte(register);
                            int expected = register == ViaRig.Timer1Low ? counter[clock] & 0xFF
                                : register == ViaRig.Timer1High ? counter[clock] >> 8
                                : register == ViaRig.Timer1LatchLow ? value : 0;
                            all.Same("N {0}, byte read in clock {1}", expected, read, value, readIn);
                            flag = register == ViaRig.Timer1Low ? 0 : flag;
                        }
                    }
                }
            }

            all.AssertAllSame(10000);
        }

        /// <summary>
        /// Register 5 written in each clock. Up to and including the clock that shows 0 there is no
        /// flag from the old count; in every clock the timer starts anew with the new value and gives
        /// one flag of its own. For the clock that shows $FFFF only the new count and its flag are
        /// checked, not what the old flag does. [R] Figure 14, Timer 1 Free-Run Mode; [D 16b];
        /// [T: via5].
        /// </summary>
        [Test]
        public void StartedAnewInEachClock([Values(OneShot, FreeRun)] int mode)
        {
            const int second = 7;
            Comparison all = new Comparison();
            int[] counter = new int[60];
            bool[] timeOut = new bool[60];
            for (int value = 0; value <= 20; value++)
            {
                int end = value + 2;
                for (int writtenIn = 1; writtenIn <= (2 * end) + 2; writtenIn++)
                {
                    MOS6522VIA via = NewChip(mode);
                    ViaRig.StartTimer1(via, value);
                    for (int clock = 1; clock <= writtenIn; clock++)
                    {
                        via.Tick();
                        if (clock < end)
                        {
                            all.Same("N {0}: no flag in clock {1}", 0, ViaRig.Flag(via, ViaRig.FlagTimer1), value, clock);
                        }
                    }

                    // The low latch byte in the same clock, as a second write: only the value counts here.
                    via.WriteByte(ViaRig.Timer1LatchLow, second);
                    via.WriteByte(ViaRig.Timer1High, 0);
                    bool isOpenCase = writtenIn % end == 0 && (mode == FreeRun || writtenIn == end);
                    ViaRig.Timer1Course(second, second, Never, 0, counter, timeOut);
                    bool isSeen = false;
                    for (int clock = 1; clock < counter.Length; clock++)
                    {
                        via.Tick();
                        isSeen |= timeOut[clock];
                        all.Same("N {0}, written in clock {1}: counter {2} clocks later", counter[clock], ViaRig.Counter1(via), value, writtenIn, clock);
                        if (isOpenCase && !isSeen)
                        {
                            if (clock == 2)
                            {
                                via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer1);
                            }

                            if (clock <= 2)
                            {
                                continue;
                            }
                        }

                        all.Same("N {0}, written in clock {1}: flag {2} clocks later", isSeen ? 1 : 0, ViaRig.Flag(via, ViaRig.FlagTimer1), value, writtenIn, clock);
                    }
                }
            }

            all.AssertAllSame(20000);
        }

        /// <summary>
        /// A latch register written in each clock: the count in progress goes on, and the first
        /// reload in or after that clock takes the new byte, also when it is written in the very clock
        /// that shows $FFFF. Registers 4 and 6 leave the flag alone; register 7 clears it. What the
        /// flag does when register 7 is written in the clock of the time-out is not looked at. [R]
        /// Figures 13 and 14, Timer 1 Free-Run Mode; [W] Table 2-7; [D 16a, 16c]; [T: via3a, via5,
        /// via_t1irqack].
        /// </summary>
        /// <param name="mode">
        /// One-shot or free run.
        /// </param>
        /// <param name="register">
        /// The latch register.
        /// </param>
        [Test]
        public void LatchWrittenInEachClock(
            [Values(OneShot, FreeRun)] int mode,
            [Values(ViaRig.Timer1Low, ViaRig.Timer1LatchLow, ViaRig.Timer1LatchHigh)] uint register)
        {
            Comparison all = new Comparison();
            int[] counter = new int[70];
            bool[] timeOut = new bool[70];
            bool isHigh = register == ViaRig.Timer1LatchHigh;
            for (int value = 0; value <= 20; value++)
            {
                int newLatch = isHigh ? 0x300 | value : 9;
                for (int writtenIn = 1; writtenIn <= (2 * value) + 6; writtenIn++)
                {
                    MOS6522VIA via = NewChip(mode);
                    ViaRig.Timer1Course(value, value, writtenIn, newLatch, counter, timeOut);
                    ViaRig.StartTimer1(via, value);
                    int flag = 0;
                    int turns = 0;
                    bool isUnknown = false;
                    for (int clock = 1; clock < counter.Length; clock++)
                    {
                        via.Tick();
                        if (timeOut[clock])
                        {
                            if (mode == FreeRun || turns == 0)
                            {
                                flag = 1;
                                isUnknown = false;
                            }

                            turns++;
                        }

                        all.Same("N {0}, written in clock {1}: counter in clock {2}", counter[clock], ViaRig.Counter1(via), value, writtenIn, clock);
                        if (!isUnknown)
                        {
                            all.Same("N {0}, written in clock {1}: flag in clock {2}", flag, ViaRig.Flag(via, ViaRig.FlagTimer1), value, writtenIn, clock);
                        }

                        if (clock == writtenIn)
                        {
                            via.WriteByte(register, (byte)(isHigh ? newLatch >> 8 : newLatch));
                            if (isHigh)
                            {
                                isUnknown = timeOut[clock];
                                flag = 0;
                            }
                        }
                    }
                }
            }

            all.AssertAllSame(20000);
        }

        /// <summary>
        /// Every access that has nothing to do with timer 1, in each clock around the time-out: count
        /// and flag are the same as without it. Registers of both timers' tables, section 2 of the
        /// description; [R] Figures 5 to 14.
        /// </summary>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        [Test]
        public void OtherRegistersInEachClock_ChangeNothing(
            [Values(0u, 1u, 2u, 3u, 8u, 9u, 10u, 11u, 12u, 13u, 14u, 15u)] uint register, [Values] bool isWrite)
        {
            Comparison all = new Comparison();
            int[] counter = new int[40];
            bool[] timeOut = new bool[40];
            byte[] values = register == ViaRig.Auxiliary ? new byte[] { 0x40, 0x7F }
                : register == ViaRig.Flags ? new byte[] { 0x00, 0xBF }
                : new byte[] { 0x00, 0xFF };
            ViaRig.Timer1Course(5, 5, Never, 0, counter, timeOut);
            for (int choice = 0; choice < 2; choice++)
            {
                for (int accessIn = 1; accessIn < 20; accessIn++)
                {
                    MOS6522VIA via = NewChip(FreeRun);
                    ViaRig.StartTimer1(via, 5);
                    int flag = 0;
                    for (int clock = 1; clock < counter.Length; clock++)
                    {
                        via.Tick();
                        flag |= timeOut[clock] ? 1 : 0;
                        all.Same("access in clock {0}: counter in clock {1}", counter[clock], ViaRig.Counter1(via), accessIn, clock);
                        all.Same("access in clock {0}: flag in clock {1}", flag, ViaRig.Flag(via, ViaRig.FlagTimer1), accessIn, clock);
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
        /// Register 11 bit 6 changed in each clock. From free run to one-shot: the next time-out still
        /// gives a flag, no later one does. From one-shot to free run before the time-out: the timer
        /// goes on in free run. After the time-out: it stays quiet, but the counter goes on. The
        /// change from one-shot in the very clock of the time-out is left out. [D 16b]; [T: via3a].
        /// </summary>
        /// <param name="isToFreeRun">
        /// Direction of the change.
        /// </param>
        [Test]
        public void ModeChangedInEachClock([Values] bool isToFreeRun)
        {
            Comparison all = new Comparison();
            int[] counter = new int[100];
            bool[] timeOut = new bool[100];
            for (int value = 1; value <= 20; value++)
            {
                int end = value + 2;
                ViaRig.Timer1Course(value, value, Never, 0, counter, timeOut);
                for (int changedIn = 1; changedIn <= (2 * end) + 1; changedIn++)
                {
                    if (isToFreeRun && changedIn == end)
                    {
                        continue;
                    }

                    MOS6522VIA via = NewChip(isToFreeRun ? OneShot : FreeRun);
                    ViaRig.StartTimer1(via, value);
                    int lastFlag = isToFreeRun
                        ? (changedIn < end ? int.MaxValue : end)
                        : ((changedIn / end) + 1) * end;
                    int flag = 0;
                    for (int clock = 1; clock < counter.Length; clock++)
                    {
                        via.Tick();
                        flag = clock % end == 0 && clock <= lastFlag ? 1 : flag;
                        all.Same("N {0}, changed in clock {1}: counter in clock {2}", counter[clock], ViaRig.Counter1(via), value, changedIn, clock);
                        all.Same("N {0}, changed in clock {1}: flag in clock {2}", flag, ViaRig.Flag(via, ViaRig.FlagTimer1), value, changedIn, clock);
                        if (clock == changedIn)
                        {
                            via.WriteByte(ViaRig.Auxiliary, (byte)(isToFreeRun ? FreeRun : OneShot));
                        }

                        if (clock % end == 1 && clock > end)
                        {
                            via.WriteByte(ViaRig.Flags, ViaRig.FlagTimer1);
                            flag = 0;
                        }
                    }
                }
            }

            all.AssertAllSame(20000);
        }

        /// <summary>
        /// The low and the high latch byte each go to the counter with the write of register 5, and
        /// that write sets the high latch too: every byte value at both places. [R] Figures 13 and 14.
        /// </summary>
        [Test]
        public void LoadAndLatches_EveryByteValue()
        {
            Comparison all = new Comparison();
            for (int low = 0; low < 256; low++)
            {
                int high = (low * 167) & 0xFF;
                MOS6522VIA via = NewChip(OneShot);
                ViaRig.Put(via, ViaRig.Timer1LatchHigh, 0x5A);
                ViaRig.Put(via, (low & 1) == 0 ? ViaRig.Timer1Low : ViaRig.Timer1LatchLow, low);
                all.Same("low latch {0} before the start", low, ViaRig.Get(via, ViaRig.Timer1LatchLow), low);
                all.Same("high latch before the start, low {0}", 0x5A, ViaRig.Get(via, ViaRig.Timer1LatchHigh), low);
                ViaRig.Put(via, ViaRig.Timer1High, high);
                all.Same("counter, low {0}", (high << 8) | low, ViaRig.Counter1(via), low);
                all.Same("high latch, low {0}", high, ViaRig.Get(via, ViaRig.Timer1LatchHigh), low);
                all.Same("low latch, low {0}", low, ViaRig.Get(via, ViaRig.Timer1LatchLow), low);
            }

            all.AssertAllSame(256 * 5);
        }
    }
}
