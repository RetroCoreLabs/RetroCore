//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Scheduler.Tests
{
    /// <summary>
    /// <see cref="DeviceScheduler.RunBehindNanoseconds"/> with <see cref="IRunBehindDevice"/>: a
    /// device with a processor of its own may be called less often, every clock still counted.
    /// </summary>
    [TestFixture]
    public class DeviceSchedulerRunBehindTests
    {
        // 1 MHz: one tick is 1000 ns.
        private const double OneMhz = 1_000_000;

        [Test]
        public void Exact_by_default_a_busy_device_is_called_on_every_clock()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 32_000 };
            scheduler.RegisterDeviceByInterval(device, 1, "coprocessor");

            scheduler.ProcessTicks(100);

            Assert.That(scheduler.RunBehindNanoseconds, Is.EqualTo(0));
            Assert.That(device.Calls.Count, Is.EqualTo(100));
            Assert.That(device.Clocks, Is.EqualTo(100));
        }

        [Test]
        public void A_busy_device_allowed_5_us_is_called_every_6_clocks_and_gets_every_clock()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 32_000 };
            scheduler.RegisterDeviceByInterval(device, 1, "coprocessor");
            scheduler.RunBehindNanoseconds = 5_000;

            scheduler.ProcessTicks(60);

            // Called on tick 1, then asleep 5 clocks each time: 7, 13, ..., 55, each standing for 6.
            Assert.That(device.Calls, Is.EqualTo(new long[] { 1, 7, 13, 19, 25, 31, 37, 43, 49, 55 }));
            Assert.That(device.ClocksPerCall[1], Is.EqualTo(6));
            Assert.That(device.Clocks, Is.EqualTo(55), "every clock up to the last call, none twice");
        }

        [Test]
        public void The_device_limit_caps_the_machine_setting()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 3_000 };
            scheduler.RegisterDeviceByInterval(device, 1, "coprocessor");
            scheduler.RunBehindNanoseconds = 32_000;

            scheduler.ProcessTicks(13);

            Assert.That(device.Calls, Is.EqualTo(new long[] { 1, 5, 9, 13 }), "3 us = 3 clocks at most");
        }

        [Test]
        public void A_device_that_cannot_run_behind_now_is_called_on_every_clock()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 32_000, CanNow = false };
            scheduler.RegisterDeviceByInterval(device, 1, "coprocessor");
            scheduler.RunBehindNanoseconds = 32_000;

            scheduler.ProcessTicks(50);

            Assert.That(device.Calls.Count, Is.EqualTo(50));
        }

        [Test]
        public void A_device_with_later_work_sleeps_to_it_and_one_without_work_until_woken()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor later = new Coprocessor { Limit = 32_000, Answer = 20 };
            Coprocessor idle = new Coprocessor { Limit = 32_000, Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByInterval(later, 1, "later");
            scheduler.RegisterDeviceByInterval(idle, 1, "idle");
            scheduler.RunBehindNanoseconds = 5_000;

            scheduler.ProcessTicks(50);

            // An answer longer than the run-behind time is kept as it is.
            Assert.That(later.Calls, Is.EqualTo(new long[] { 1, 22, 43 }));
            Assert.That(idle.Calls, Is.EqualTo(new long[] { 1 }));
        }

        [Test]
        public void A_wake_from_the_host_side_brings_it_up_to_date_with_the_exact_clocks()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 32_000 };
            scheduler.RegisterDeviceByInterval(device, 1, "coprocessor");
            scheduler.RunBehindNanoseconds = 10_000;
            scheduler.ProcessTicks(4);

            // The host reads a register at tick 4: clocks 2, 3 and 4 are handed over at once.
            device.Wake!();
            Assert.That(device.Calls, Is.EqualTo(new long[] { 1, 4 }));
            Assert.That(device.ClocksPerCall[1], Is.EqualTo(3));

            scheduler.ProcessTicks(20);
            Assert.That(device.Calls[2], Is.EqualTo(5), "on its next clock, then asleep 10 clocks");
            Assert.That(device.Calls[3], Is.EqualTo(16));
        }

        [Test]
        public void Other_devices_keep_their_calls_and_their_order()
        {
            DeviceScheduler exact = new DeviceScheduler(OneMhz);
            DeviceScheduler behind = new DeviceScheduler(OneMhz);
            List<long> exactTicks = new List<long>();
            List<long> behindTicks = new List<long>();
            exact.RegisterDeviceByInterval(new Coprocessor { Limit = 32_000 }, 1, "coprocessor");
            exact.RegisterDeviceByInterval(new Recorder(exactTicks), 3, "timer");
            behind.RegisterDeviceByInterval(new Coprocessor { Limit = 32_000 }, 1, "coprocessor");
            behind.RegisterDeviceByInterval(new Recorder(behindTicks), 3, "timer");
            behind.RunBehindNanoseconds = 32_000;

            exact.ProcessTicks(1000);
            behind.ProcessTicks(1000);

            Assert.That(behindTicks, Is.EqualTo(exactTicks));
            Assert.That(exact.CurrentTime, Is.EqualTo(behind.CurrentTime));
        }

        [Test]
        public void The_setting_follows_a_clock_change_and_a_new_registration()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 32_000 };
            scheduler.RunBehindNanoseconds = 4_000;
            scheduler.RegisterDeviceByInterval(device, 1, "coprocessor");
            scheduler.ProcessTicks(10);
            Assert.That(device.Calls, Is.EqualTo(new long[] { 1, 6 }), "registered after the setting: 4 clocks");

            // Twice the CPU clock: the device keeps its 1 MHz (every 2 ticks now), so 4 us is still
            // 4 of its clocks; a call and 4 skipped clocks are 10 ticks.
            scheduler.UpdateCpuClockSpeed(2 * OneMhz);
            device.Calls.Clear();
            scheduler.ProcessTicks(30);
            Assert.That(device.Calls[1] - device.Calls[0], Is.EqualTo(10));
        }

        [Test]
        public void A_device_whose_clock_changes_with_the_cpu_clock_gets_the_time_in_its_new_clocks()
        {
            // A 1.5 MHz device on a 1 MHz CPU is clocked once per tick (1 MHz): 4 us = 4 clocks.
            // At 2 MHz it gets its 1.5 MHz (every 1.33 ticks): 4 us = 6 clocks, so a call and 6
            // skipped clocks are 7 of its clocks, 9 or 10 ticks. Still at 4 clocks it would be 6 or 7.
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Coprocessor device = new Coprocessor { Limit = 32_000 };
            scheduler.RunBehindNanoseconds = 4_000;
            scheduler.RegisterDeviceByFrequency(device, 1.5 * OneMhz, "coprocessor");
            scheduler.ProcessTicks(10);
            Assert.That(device.Calls, Is.EqualTo(new long[] { 1, 6 }));

            scheduler.UpdateCpuClockSpeed(2 * OneMhz);
            device.Calls.Clear();
            scheduler.ProcessTicks(40);
            Assert.That(device.Calls[2] - device.Calls[1], Is.InRange(9, 10));
        }

        [Test]
        public void A_negative_time_is_refused()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Assert.Throws<ArgumentOutOfRangeException>(() => scheduler.RunBehindNanoseconds = -1);
        }

        /// <summary>A device with a processor of its own: busy (answers 0) unless told otherwise.</summary>
        private sealed class Coprocessor : IRunBehindDevice
        {
            public readonly List<long> Calls = new List<long>();
            public readonly List<long> ClocksPerCall = new List<long>();
            public long Clocks;
            public long Limit;
            public bool CanNow = true;
            public long Answer;
            public DeviceWake? Wake;

            public long MaximumRunBehindNanoseconds => Limit;

            public bool CanRunBehindNow => CanNow;

            public void AttachWake(DeviceWake wake, double clockHz) => Wake = wake;

            public long ClocksUntilWork() => Answer;

            public void Clock(in SchedulerTick tick)
            {
                Calls.Add(tick.CpuTick);
                ClocksPerCall.Add(tick.Clocks);
                Clocks += tick.Clocks;
            }
        }

        /// <summary>A plain device that writes down its ticks.</summary>
        private sealed class Recorder : ISchedulableDevice
        {
            private readonly List<long> _ticks;

            public Recorder(List<long> ticks) => _ticks = ticks;

            public void Clock(in SchedulerTick tick) => _ticks.Add(tick.CpuTick);
        }
    }
}
