//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.Testing;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// A 6522 that sleeps between its clocks against one that gets every clock, with random traffic on
    /// all registers and all pins, close together, and the contract a sleeping chip has with the
    /// scheduler.
    /// </summary>
    /// <remarks>
    /// The contract is that of <see cref="IWakeableDevice"/>: no clock that is skipped may change
    /// anything that can be seen, and the chip wakes itself before it handles anything from outside.
    /// </remarks>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public sealed class MOS6522SleepTrafficTests
    {
        private const double Hz = 1_000_000.0;

        /// <summary>
        /// Adds up everything a chip tells its board, in order.
        /// </summary>
        private sealed class Board
        {
            private readonly MOS6522VIA _via;
            private int _bits;

            /// <summary>
            /// Connects it.
            /// </summary>
            /// <param name="via">
            /// The chip.
            /// </param>
            public Board(MOS6522VIA via)
            {
                _via = via;
                via.OnInterruptChanged += level => Add(1, level ? 1 : 0);
                via.OnCa2Output += level => Add(2, level ? 1 : 0);
                via.OnCb2Output += level => Add(3, level ? 1 : 0);
                via.OnPortAOutput += (data, mask) => Add(4, (data << 8) | mask);
                via.OnPortAWrite += (data, mask) => Add(5, (data << 8) | mask);
                via.OnPortBOutput += (data, mask) => Add(6, (data << 8) | mask);
                via.OnPortBDirection += (data, mask) => Add(7, (data << 8) | mask);
                via.OnPortARead += value => Add(8, value);
                via.OnPortBRead += value => Add(9, value);
                via.OnCb1Output += level => Add(10, level ? 1 : 0);
                via.OnShiftInClock += AnswerBit;
            }

            /// <summary>
            /// Notices so far.
            /// </summary>
            public int Count { get; private set; }

            /// <summary>
            /// A number that depends on every notice and on their order.
            /// </summary>
            public ulong Sum { get; private set; }

            private void Add(int kind, int value)
            {
                Count++;
                Sum = (Sum * 1099511628211UL) + (ulong)((kind << 16) | value) + 1;
            }

            private void AnswerBit()
            {
                Add(11, 0);
                _bits++;
                _via.SetCb2Input((_bits % 3) == 0);
            }
        }

        /// <summary>
        /// Random accesses, looks, edges on all four lines, pin values, pulses, single bits, whole bytes
        /// and resets on both chips, 1 to 40 clocks apart and now and then far apart. In every clock
        /// both must have told the same in the same order, and every byte read must be the same.
        /// </summary>
        /// <param name="seed">
        /// Start of the random numbers.
        /// </param>
        [Test]
        public void RandomTraffic_GivesTheSameAsEveryClock([Range(1, 12)] int seed)
        {
            Random random = new Random(seed);
            MOS6522VIA sleeper = new MOS6522VIA("sleeps");
            MOS6522VIA awake = new MOS6522VIA("every clock");
            Board sleeperBoard = new Board(sleeper);
            Board awakeBoard = new Board(awake);
            SleepCheck check = new SleepCheck(Hz, Hz, sleeper, awake);
            Comparison all = new Comparison();
            int next = 5;
            for (int tick = 0; tick < 250_000; tick++)
            {
                check.Tick();
                if (sleeperBoard.Sum != awakeBoard.Sum || sleeperBoard.Count != awakeBoard.Count || sleeper.PortBPin7 != awake.PortBPin7)
                {
                    Assert.Fail("the chips told their boards something different, first seen in clock " + tick);
                }

                if (tick < next)
                {
                    continue;
                }

                next = tick + (random.Next(20) == 0 ? random.Next(1, 2000) : random.Next(1, 40));
                int action = random.Next(100);
                int number = random.Next(65536);
                int first = Act(sleeper, action, number);
                int second = Act(awake, action, number);
                all.Same("action {0}, number {1}, clock {2}", second, first, action, number, tick);
            }

            all.AssertAllSame(1000);
            Assert.That(awakeBoard.Count, Is.GreaterThan(500), "notices compared");
            Assert.That(check.SleeperCalls, Is.LessThan(check.Clocks), "it has slept at all");
        }

        /// <summary>
        /// One thing done to a chip.
        /// </summary>
        /// <returns>
        /// What it gave back, or 0.
        /// </returns>
        private static int Act(MOS6522VIA via, int action, int number)
        {
            uint register = (uint)(number & 15);
            byte value = (byte)(number >> 8);
            bool level = (number & 1) != 0;
            if (action < 38)
            {
                // Small high bytes, so that the timers run out within the test.
                if (register == ViaRig.Timer1High || register == ViaRig.Timer2High || register == ViaRig.Timer1LatchHigh)
                {
                    value = (byte)(value & 1);
                }

                via.WriteByte(register, value);
                return 0;
            }

            if (action < 62)
            {
                return via.ReadByte(register);
            }

            if (action < 66)
            {
                return via.PeekByte(register);
            }

            if (action < 71)
            {
                via.SetCa1(level);
            }
            else if (action < 75)
            {
                via.SetCa2Input(level);
            }
            else if (action < 80)
            {
                via.SetCb1(level);
            }
            else if (action < 84)
            {
                via.SetCb2Input(level);
            }
            else if (action < 87)
            {
                via.SetPortAInput(value);
            }
            else if (action < 90)
            {
                via.SetPortBInput(value);
            }
            else if (action < 94)
            {
                via.PulsePb6Negative();
            }
            else if (action < 95)
            {
                via.SetCb2Input(level);
                via.SetCb1(false);
            }
            else if (action < 96)
            {
                via.SetCb1(true);
                return via.Cb2OutputLevel ? 1 : 0;
            }
            else if (action < 97)
            {
                via.SetCb1((value & 1) != 0);
            }
            else if (action < 98)
            {
                via.SetCb2Input(false);
            }
            else if (action < 99)
            {
                via.TriggerIrq((IrqFlags)(value & 0x7F));
            }
            else if ((number & 7) == 0)
            {
                via.Reset();
            }

            return via.InterruptAck(0) ? 1 : 0;
        }

        /// <summary>
        /// The number of clocks a chip says it can sleep: clocked through them one by one it tells its
        /// board nothing, and flags and PB7 stay as they are. Many random states.
        /// </summary>
        [Test]
        public void ClocksUntilWork_NothingIsSeenInThem([Range(1, 6)] int seed)
        {
            Random random = new Random(seed * 1000);
            Comparison all = new Comparison();
            MOS6522VIA via = ViaRig.NewChip();
            Board board = new Board(via);
            long slept = 0;
            for (int round = 0; round < 5000; round++)
            {
                for (int i = 0; i < 4; i++)
                {
                    Act(via, random.Next(90), random.Next(65536));
                    ViaRig.Run(via, random.Next(6));
                }

                long clocks = Math.Min(via.ClocksUntilWork(), 700);
                int count = board.Count;
                int flags = via.PeekByte(ViaRig.Flags);
                bool pin = via.PortBPin7;
                ViaRig.Run(via, (int)clocks);
                slept += clocks;
                all.Same("round {0}, {1} clocks, notices", count, board.Count, round, (int)clocks);
                all.Same("round {0}, {1} clocks, flags", flags, via.PeekByte(ViaRig.Flags), round, (int)clocks);
                all.Same("round {0}, {1} clocks, PB7", pin ? 1 : 0, via.PortBPin7 ? 1 : 0, round, (int)clocks);
            }

            all.AssertAllSame(15000);
            Assert.That(slept, Is.GreaterThan(10000), "clocks slept");
        }

        /// <summary>
        /// A timer counts on while the chip sleeps: before a counter byte is read or looked at, the chip
        /// calls for the clocks it has missed, and at that call nothing has happened yet.
        /// </summary>
        /// <param name="register">
        /// 4, 5, 8 or 9: a byte of a counter.
        /// </param>
        /// <param name="isLook">
        /// Looked at, or read by the processor.
        /// </param>
        [Test]
        public void CounterReadWhileItSleeps_CallsForTheMissedClocksFirst([Values(4, 5, 8, 9)] int register, [Values] bool isLook)
        {
            MOS6522VIA via = ViaRig.NewChip();
            int calls = 0;
            bool isAsleep = false;
            via.AttachWake(
                () =>
                {
                    calls++;
                    if (isAsleep)
                    {
                        isAsleep = false;
                        ViaRig.Run(via, 300);
                    }
                },
                Hz);
            ViaRig.StartTimer1(via, 0x1234);
            via.Tick();
            ViaRig.StartTimer2(via, 0x2345);
            via.Tick();
            int before = register < 8 ? ViaRig.Counter1(via) : ViaRig.Counter2(via);
            Assert.That(via.ClocksUntilWork(), Is.GreaterThan(300), "it may sleep that long");
            isAsleep = true;
            calls = 0;

            int value = isLook ? via.PeekByte((uint)register) : via.ReadByte((uint)register);

            Assert.That(calls, Is.GreaterThanOrEqualTo(1), "calls");
            Assert.That(value, Is.EqualTo(((before - 300) >> ((register & 1) * 8)) & 0xFF));
        }
    }
}
