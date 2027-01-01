//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Testing;
using static RetroCore.Chips.MOS.Tests.CiaTestChip;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The CIA asleep between its clocks. This is a rule of the scheduler and not of the chip: the chip says how many
    /// clocks may be left out, and in every clock it must show what a chip shows that gets each one.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.All)]
    public class CiaSleepTests
    {
        private const double ClockHz = 1_000_000;

        /// <summary>
        /// What happens to a chip, with the clock it happened in.
        /// </summary>
        private sealed class Watched
        {
            private readonly List<long> _log = new List<long>();

            public Watched(DeviceType part, bool pinRate)
            {
                Chip = new MOS6526("CIA-Test", part);
                Chip.SetAddressRange(0, 15);
                Chip.Reset();
                if (pinRate)
                {
                    Chip.SetTodPinRate((uint)ClockHz, 20_000);
                }
                else
                {
                    Chip.SetTodCyclesPerTenth(131);
                }
                Chip.OnInterruptChanged += level => Note(1, level ? 1 : 0);
                Chip.OnCntOutput += level => Note(2, level ? 1 : 0);
                Chip.OnSpOutput += level => Note(3, level ? 1 : 0);
                Chip.OnSerialOutput += value => Note(4, value);
                Chip.OnSerialInput += value => Note(5, value);
                Chip.OnPortWrite += (port, value) => Note(6 + (int)port, value);
                Chip.OnSerialDirectionChanged += output => Note(8, output ? 1 : 0);
            }

            public MOS6526 Chip { get; }

            public long Clock { get; set; }

            public List<long> Log => _log;

            public void Note(int kind, int value) => _log.Add(Clock << 16 | (long)kind << 8 | (long)(byte)value);
        }

        /// <summary>
        /// Two chips with the same random traffic, one asleep and one that gets every clock: the same reads, the same pins
        /// in the same clocks, and the same sixteen registers whenever they are looked at. The traffic favours what goes
        /// wrong easily: short timers, both timers coupled, the serial port turned round, edges on CNT and FLAG, time and
        /// alarm close together.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="seed">
        /// Start of the random numbers.
        /// </param>
        [Test]
        public void AsleepOrNot_EverythingIsTheSame(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA6526R2, DeviceType.CIA8520)] DeviceType part, [Range(0, 15)] int seed)
        {
            int[] gaps = { 3, 12, 60, 900 };
            Random random = new Random(seed * 7919 + 1);
            Watched asleep = new Watched(part, seed % 2 == 0);
            Watched awake = new Watched(part, seed % 2 == 0);
            SleepCheck check = new SleepCheck(ClockHz, ClockHz, asleep.Chip, awake.Chip);
            int gap = gaps[seed / 2 % gaps.Length];
            int next = 1;
            int compared = 0;
            for (int clock = 1; clock <= 60_000; clock++)
            {
                asleep.Clock = clock;
                awake.Clock = clock;
                check.Tick();
                if (--next > 0)
                {
                    continue;
                }
                next = 1 + random.Next(gap);
                int action = random.Next(24);
                int value = random.Next(65536);
                Act(asleep, action, value);
                Act(awake, action, value);
                Assert.That(asleep.Log, Has.Count.EqualTo(awake.Log.Count), $"clock {clock}, action {action}");
                for (; compared < awake.Log.Count; compared++)
                {
                    if (asleep.Log[compared] != awake.Log[compared])
                    {
                        Assert.That($"{asleep.Log[compared]:X}", Is.EqualTo($"{awake.Log[compared]:X}"), $"clock {clock}, event {compared}");
                    }
                }
            }
            Assert.That(awake.Log, Has.Count.GreaterThan(100), "something must have happened");
            Assert.That(check.Clocks, Is.EqualTo(60_000));
            if (gap == 900)
            {
                Assert.That(check.SleeperCalls, Is.LessThan(45_000), "it did sleep");
            }
        }

        private static void Act(Watched watched, int action, int value)
        {
            MOS6526 cia = watched.Chip;
            byte low = (byte)value;
            uint register = (uint)(value >> 12);
            uint timer = (value & 0x100) != 0 ? TimerA : TimerB;
            switch (action)
            {
                case 0:
                case 1:
                    watched.Note(0x10 + (int)register, cia.ReadByte(register));
                    break;
                case 2:
                    watched.Note(0x1D, cia.ReadByte(Interrupt));
                    break;
                case 3:
                case 4:
                    // Every register, without an effect.
                    for (uint i = 0; i < 16; i++)
                    {
                        watched.Note(0x20 + (int)i, cia.PeekByte(i));
                    }
                    break;
                case 5:
                    cia.SetFlagInput((value & 1) != 0);
                    break;
                case 6:
                case 7:
                case 8:
                    cia.SetSpInput((value & 1) != 0);
                    cia.SetCntInput((value & 2) != 0);
                    break;
                case 9:
                    cia.SetTodInput((value & 1) != 0);
                    break;
                case 10:
                case 11:
                    cia.WriteByte(timer, (byte)(value % 50));
                    cia.WriteByte(timer + 1, (byte)((value & 0x600) == 0 ? 1 : 0));
                    cia.WriteByte(ControlOf(timer), (byte)(low | 1));
                    break;
                case 12:
                    // Timer B on timer A, or on CNT.
                    cia.WriteByte(TimerB, (byte)(value % 5));
                    cia.WriteByte(TimerB + 1, 0);
                    cia.WriteByte(ControlB, (byte)(0x11 | value & 0x60));
                    break;
                case 13:
                    cia.WriteByte(ControlA, (byte)(0x41 | value & 0x18));
                    cia.WriteByte(SerialData, low);
                    break;
                case 14:
                    cia.WriteByte(SerialData, low);
                    break;
                case 15:
                    cia.WriteByte(ControlA, (byte)(value & 0x49));
                    break;
                case 16:
                case 17:
                    cia.WriteByte(Interrupt, low);
                    break;
                case 18:
                    // An alarm a few tenths ahead.
                    SetTimeAndAlarm(cia, value & 3);
                    break;
                case 19:
                    if (value < 2000)
                    {
                        cia.Reset();
                    }
                    break;
                case 20:
                    cia.WriteByte(ControlOf(timer), (byte)(value & 0x19));
                    break;
                default:
                    cia.WriteByte(register, low);
                    break;
            }
        }

        private static void SetTimeAndAlarm(MOS6526 cia, int tenths)
        {
            cia.WriteByte(ControlB, 0x80);
            cia.WriteByte(Hours, 0x02);
            cia.WriteByte(Minutes, 0x00);
            cia.WriteByte(Seconds, 0x00);
            cia.WriteByte(Tenths, (byte)tenths);
            cia.WriteByte(ControlB, 0x00);
            cia.WriteByte(Hours, 0x01);
            cia.WriteByte(Minutes, 0x59);
            cia.WriteByte(Seconds, 0x59);
            cia.WriteByte(Tenths, 8);
        }

        /// <summary>
        /// A timer that counts steadily and shows v may be left alone for v - 1 clocks: in the clock after them it comes to
        /// its underflow.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        /// <param name="timer">
        /// Which timer.
        /// </param>
        [Test]
        public void CountingTimer_SleepsUntilItsUnderflow(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Values(TimerA, TimerB)] uint timer)
        {
            CiaTestChip cia = Settled(part);
            cia.SetLatch(timer, 0x0234);
            cia.Write(ControlOf(timer), 0x11);
            cia.Run(2);
            Assert.That(cia.Chip.ClocksUntilWork(), Is.Zero, "the start is still on its way");
            cia.Run(Settle);
            for (int value = cia.Counter(timer); value > 1; value--)
            {
                Assert.That(cia.Counter(timer), Is.EqualTo(value));
                Assert.That(cia.Chip.ClocksUntilWork(), Is.EqualTo(value - 1));
                cia.Run(1);
            }
        }

        /// <summary>
        /// With both timers counting, the one that is first decides.
        /// </summary>
        [Test]
        public void TwoTimers_TheFirstOneDecides()
        {
            CiaTestChip cia = Settled(DeviceType.CIA6526R1);
            cia.SetLatch(TimerA, 200);
            cia.SetLatch(TimerB, 90);
            cia.Write(ControlA, 0x11);
            cia.Write(ControlB, 0x11);
            cia.Run(Settle);
            Assert.That(cia.Chip.ClocksUntilWork(), Is.EqualTo(cia.Counter(TimerB) - 1));
        }

        /// <summary>
        /// Timers that stand, or count CNT or timer A, and a stopped clock of day never need a clock by themselves.
        /// </summary>
        /// <param name="controlA">
        /// Control A.
        /// </param>
        /// <param name="controlB">
        /// Control B.
        /// </param>
        [TestCase(0x00, 0x00)]
        [TestCase(0x21, 0x21)]
        [TestCase(0x21, 0x41)]
        [TestCase(0x00, 0x61)]
        [TestCase(0x40, 0x00)]
        public void NothingToDo_NeverNeedsAClock(int controlA, int controlB)
        {
            CiaTestChip cia = Settled(DeviceType.CIA6526R1);
            cia.Write(ControlA, controlA);
            cia.Write(ControlB, controlB);
            cia.Run(Settle);
            Assert.That(cia.Chip.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        /// <summary>
        /// The TOD pin is looked after also while the clock is stopped: the answer goes up to its next pulse.
        /// </summary>
        [Test]
        public void TodPin_IsCalledForEachPulse()
        {
            CiaTestChip cia = new CiaTestChip();
            cia.Chip.SetTodPinRate(1000, 10);
            cia.Run(210);
            for (int clock = 210; clock < 299; clock++)
            {
                Assert.That(cia.Chip.ClocksUntilWork(), Is.EqualTo(299 - clock), $"clock {clock}, pulse at 300");
                cia.Run(1);
            }
        }

        /// <summary>
        /// A call for several clocks does what as many calls do. The chip that gets it is never asked for more clocks than
        /// it says it can do without, and one.
        /// </summary>
        /// <param name="part">
        /// Which chip.
        /// </param>
        [Test]
        public void OneCallForManyClocks_IsTheSame([Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part)
        {
            CiaTestChip each = new CiaTestChip(part);
            MOS6526 leaps = new MOS6526("CIA-Test", part);
            leaps.SetAddressRange(0, 15);
            leaps.Reset();
            byte[] registers = { 4, 5, 6, 7, 0xE, 0xF, 0xC };
            byte[] values = { 0x37, 0x01, 0x03, 0x00, 0x57, 0x47, 0x6B };
            for (int i = 0; i < registers.Length; i++)
            {
                each.Write(registers[i], values[i]);
                leaps.WriteByte(registers[i], values[i]);
            }
            int calls = 0;
            while (each.Now < 20_000)
            {
                long clocks = Math.Min(leaps.ClocksUntilWork(), 5_000) + 1;
                each.Run((int)clocks);
                SchedulerTick tick = new SchedulerTick(each.Now * 1000, each.Now, clocks);
                leaps.Clock(in tick);
                calls++;
                for (uint register = 0; register < 16; register++)
                {
                    if (leaps.PeekByte(register) != each.Peek(register))
                    {
                        Assert.That(leaps.PeekByte(register), Is.EqualTo(each.Peek(register)), $"register {register:X}, clock {each.Now}");
                    }
                }
            }
            Assert.That(calls, Is.LessThan(5_000), "it did leave clocks out");
        }

        // A chip whose reset has gone through and whose clock of day has no pin.
        private static CiaTestChip Settled(DeviceType part)
        {
            CiaTestChip cia = new CiaTestChip(part);
            cia.Chip.SetTodCyclesPerTenth(1000);
            cia.Run(Settle);
            return cia;
        }
    }
}
