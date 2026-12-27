//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.Sound.SID;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The 6526 and the SID let the scheduler skip clocks. Two chips get the same random accesses on the
    /// same clocks, one asleep in between and one given every clock, and must do the same on every clock.
    /// </summary>
    [TestFixture]
    public class ChipSleepTests
    {
        private const double ClockHz = 985248;
        private const int Clocks = 400_000;

        // Clocks between two accesses, at most: some land on a change still on its way, some after a long sleep.
        private static readonly int[] s_gaps = { 4, 40, 600, 5_000 };

        /// <summary>The scheduler cannot see that this device can sleep, so it gets every clock.</summary>
        private sealed class EveryClock : ISchedulableDevice
        {
            private readonly ISchedulableDevice _device;

            public EveryClock(ISchedulableDevice device) => _device = device;

            public void Clock(in SchedulerTick tick) => _device.Clock(in tick);
        }

        /// <summary>Counts the calls the scheduler makes.</summary>
        private sealed class CountedCalls : IWakeableDevice
        {
            private readonly IWakeableDevice _device;

            public CountedCalls(IWakeableDevice device) => _device = device;

            public int Calls { get; private set; }

            public void AttachWake(DeviceWake wake, double clockHz) => _device.AttachWake(wake, clockHz);

            public long ClocksUntilWork() => _device.ClocksUntilWork();

            public void Clock(in SchedulerTick tick)
            {
                Calls++;
                _device.Clock(in tick);
            }
        }

        [Test]
        public void Cia_AsleepOrNot_DoesTheSameOnEveryClock(
            [Values(DeviceType.CIA6526R1, DeviceType.CIA8520)] DeviceType part, [Range(0, 11)] int seed)
        {
            List<string> asleep = RunCia(part, seed, maySleep: true);
            List<string> awake = RunCia(part, seed, maySleep: false);

            Assert.That(awake, Has.Count.GreaterThan(5), "nothing happened in this run");
            Assert.That(asleep, Is.EqualTo(awake));
        }

        [Test]
        public void Sid_AsleepOrNot_GivesTheSameSamplesOnTheSameClocks([Range(0, 7)] int seed)
        {
            List<string> asleep = RunSid(seed, maySleep: true);
            List<string> awake = RunSid(seed, maySleep: false);

            Assert.That(awake, Has.Count.GreaterThan(Clocks / 25));
            Assert.That(asleep, Is.EqualTo(awake));
        }

        [Test]
        public void IdleCia_IsCalledForItsTimeOfDayPulsesOnly()
        {
            MOS6526 cia = new MOS6526("cia");
            cia.SetTodPinRate((uint)ClockHz, 50);
            CountedCalls counted = new CountedCalls(cia);
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            scheduler.RegisterDeviceByFrequency(counted, ClockHz, "cia");

            for (int i = 0; i < (int)ClockHz; i++)
            {
                scheduler.ProcessTick();
            }

            // 50 pulses in a second, and a few clocks for the chip to settle after power-on.
            Assert.That(counted.Calls, Is.InRange(50, 60));
        }

        private static List<string> RunCia(DeviceType part, int seed, bool maySleep)
        {
            Random random = new Random(seed);
            List<string> log = new List<string>();
            MOS6526 cia = new MOS6526("cia", part);
            cia.SetAddressRange(0, 15);
            if (seed % 3 != 0)
            {
                // Pulses far quicker than the mains, so that the clock of day and its alarm take part.
                cia.SetTodPinRate((uint)ClockHz, 50_000);
            }
            else
            {
                cia.SetTodCyclesPerTenth(97);
            }
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            scheduler.RegisterDeviceByFrequency(maySleep ? cia : new EveryClock(cia), ClockHz, "cia");
            cia.OnInterruptChanged += level => log.Add($"{scheduler.CurrentTick} irq {level}");
            cia.OnCntOutput += level => log.Add($"{scheduler.CurrentTick} cnt {level}");
            cia.OnSpOutput += level => log.Add($"{scheduler.CurrentTick} sp {level}");
            cia.OnSerialOutput += value => log.Add($"{scheduler.CurrentTick} sent {value}");

            int gap = s_gaps[seed % s_gaps.Length];
            int next = 1;
            for (int clock = 0; clock < Clocks; clock++)
            {
                scheduler.ProcessTick();
                if (--next == 0)
                {
                    next = 1 + random.Next(gap);
                    AccessCia(cia, random, scheduler.CurrentTick, log);
                }
            }
            return log;
        }

        private static void AccessCia(MOS6526 cia, Random random, long tick, List<string> log)
        {
            uint register = (uint)random.Next(16);
            byte value = (byte)random.Next(256);
            switch (random.Next(12))
            {
                case 0:
                case 1:
                case 2:
                    log.Add($"{tick} read {register} {cia.ReadByte(register)}");
                    break;
                case 3:
                    log.Add($"{tick} peek {register} {cia.PeekByte(register)}");
                    break;
                case 4:
                    cia.SetFlagInput(value < 128);
                    break;
                case 5:
                    cia.SetSpInput(value < 128);
                    cia.SetCntInput((value & 1) != 0);
                    break;
                case 6:
                    cia.SetTodInput(value < 128);
                    break;
                case 7:
                    // Start a timer, mostly from its latch, with a short count often enough.
                    cia.WriteByte(4 + (register & 2), value);
                    cia.WriteByte(5 + (register & 2), (byte)(value < 160 ? 0 : value & 7));
                    cia.WriteByte(14 + ((register >> 1) & 1), (byte)(value | 1));
                    break;
                case 8:
                    cia.WriteByte(13, (byte)(0x80 | value));
                    break;
                case 9:
                    if (value < 8)
                    {
                        cia.Reset();
                    }
                    break;
                default:
                    cia.WriteByte(register, value);
                    break;
            }
        }

        private static List<string> RunSid(int seed, bool maySleep)
        {
            Random random = new Random(seed);
            List<string> log = new List<string>();
            MOS6581 sid = new MOS6581(0);
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            sid.RegisterWithSoundMixer(new SampleLog(scheduler, log));
            scheduler.RegisterDeviceByFrequency(maySleep ? sid : new EveryClock(sid), ClockHz, "sid");

            int gap = s_gaps[seed % s_gaps.Length];
            int next = 1;
            for (int clock = 0; clock < Clocks; clock++)
            {
                scheduler.ProcessTick();
                if (--next != 0)
                {
                    continue;
                }
                next = 1 + random.Next(gap);
                uint register = (uint)random.Next(32);
                byte value = (byte)random.Next(256);
                switch (random.Next(4))
                {
                    case 0:
                        log.Add($"{scheduler.CurrentTick} read {register} {sid.ReadByte(register)}");
                        break;
                    case 1:
                        log.Add($"{scheduler.CurrentTick} peek 27 {sid.PeekByte(27)} {sid.PeekByte(28)}");
                        break;
                    default:
                        sid.WriteByte(register, value);
                        break;
                }
                if (random.Next(200) == 0)
                {
                    sid.SetSampleRate(random.Next(2) == 0 ? 48000 : 44100);
                }
            }
            return log;
        }

        /// <summary>Notes each sample with the clock it came on.</summary>
        private sealed class SampleLog : ISoundMixer
        {
            private readonly DeviceScheduler _scheduler;
            private readonly List<string> _log;

            public SampleLog(DeviceScheduler scheduler, List<string> log)
            {
                _scheduler = scheduler;
                _log = log;
            }

            public int SampleRate => 44100;

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }

            public void PushSample(ISoundChip chip, float sample) => _log.Add($"{_scheduler.CurrentTick} {sample:R}");
        }
    }
}
