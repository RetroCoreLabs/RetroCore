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
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The analogue port's converter and the floppy interface let the scheduler skip clocks. Two of each get
    /// the same random accesses on the same clocks, one asleep in between and one given every clock, and must
    /// do the same on every clock.
    /// </summary>
    [TestFixture]
    public class BbcChipSleepTests
    {
        private const double ClockHz = 1_000_000;
        private const int Clocks = 400_000;

        // Clocks between two accesses, at most: some land inside a conversion or a command, some long after it.
        private static readonly int[] s_gaps = { 40, 3_000, 30_000 };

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
        public void Converter_AsleepOrNot_DoesTheSameOnEveryClock([Range(0, 5)] int seed)
        {
            List<string> asleep = RunConverter(seed, maySleep: true);
            List<string> awake = RunConverter(seed, maySleep: false);

            Assert.That(awake, Has.Count.GreaterThan(5), "nothing happened in this run");
            Assert.That(asleep, Is.EqualTo(awake));
        }

        [Test]
        public void Floppy_AsleepOrNot_DoesTheSameOnEveryClock([Range(0, 5)] int seed)
        {
            List<string> asleep = RunFloppy(seed, maySleep: true);
            List<string> awake = RunFloppy(seed, maySleep: false);

            Assert.That(awake, Has.Count.GreaterThan(5), "nothing happened in this run");
            Assert.That(asleep, Is.EqualTo(awake));
        }

        [Test]
        public void IdleChips_AreNotCalled()
        {
            CountedCalls converter = new CountedCalls(Upd7002Adc.ForModelB());
            CountedCalls floppy = new CountedCalls(new BbcAcorn1770Interface());
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            scheduler.RegisterDeviceByFrequency(converter, ClockHz, "adc");
            scheduler.RegisterDeviceByFrequency(floppy, ClockHz, "fdc");

            for (int i = 0; i < Clocks; i++)
            {
                scheduler.ProcessTick();
            }

            // The first clock, after which each says how long it may sleep.
            Assert.That(converter.Calls, Is.LessThanOrEqualTo(2));
            Assert.That(floppy.Calls, Is.LessThanOrEqualTo(2));
        }

        private static List<string> RunConverter(int seed, bool maySleep)
        {
            Random random = new Random(seed);
            List<string> log = new List<string>();
            Upd7002Adc adc = Upd7002Adc.ForModelB();
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            scheduler.RegisterDeviceByFrequency(maySleep ? adc : new EveryClock(adc), ClockHz, "adc");
            int clock = 0;
            adc.OnEndOfConversion += high => log.Add($"{clock} EOC {high} {adc.PeekByte(1):X2}{adc.PeekByte(2):X2}");

            int next = random.Next(1, 40);
            for (clock = 0; clock < Clocks; clock++)
            {
                scheduler.ProcessTick();
                if (clock != next) continue;
                next = clock + random.Next(1, s_gaps[random.Next(s_gaps.Length)]);
                adc.SetChannelMicrovolts(random.Next(Upd7002Adc.Channels), random.Next((int)Upd7002Adc.ReferenceMicrovolts));
                uint register = (uint)random.Next(4);
                if (random.Next(2) == 0) adc.WriteByte(0xFEC0 + register, (byte)random.Next(16));
                log.Add($"{clock} reads {adc.ReadByte(0xFEC0 + register):X2}");
            }
            return log;
        }

        private static List<string> RunFloppy(int seed, bool maySleep)
        {
            Random random = new Random(seed);
            List<string> log = new List<string>();
            BbcAcorn1770Interface floppy = new BbcAcorn1770Interface();
            DeviceScheduler scheduler = new DeviceScheduler(ClockHz);
            scheduler.RegisterDeviceByFrequency(maySleep ? floppy : new EveryClock(floppy), ClockHz, "fdc");
            int clock = 0;
            floppy.OnNmi += high => log.Add($"{clock} NMI {high}");

            // Restore, seek, step, read sector, read address, read track and force interrupt, without a disc.
            byte[] commands = { 0x00, 0x03, 0x10, 0x14, 0x40, 0x60, 0x80, 0xC0, 0xE0, 0xD0 };
            int next = random.Next(1, 40);
            for (clock = 0; clock < Clocks; clock++)
            {
                scheduler.ProcessTick();
                if (clock != next) continue;
                next = clock + random.Next(1, s_gaps[random.Next(s_gaps.Length)]);
                switch (random.Next(4))
                {
                    case 0:
                        floppy.WriteByte(0xFE84, commands[random.Next(commands.Length)]);
                        break;
                    case 1:
                        floppy.WriteByte(0xFE80, (byte)random.Next(16));
                        break;
                    case 2:
                        floppy.WriteByte(0xFE87, (byte)random.Next(80));
                        break;
                }
                // The status has the index pulse in it: how far the disk has turned.
                log.Add($"{clock} status {floppy.ReadByte(0xFE84):X2}");
            }
            return log;
        }
    }
}
