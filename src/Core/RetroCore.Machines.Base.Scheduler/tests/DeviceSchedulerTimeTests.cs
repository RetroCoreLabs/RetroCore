//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Scheduler.Tests
{
    /// <summary>
    /// The scheduler's emulated time is the tick count divided by the CPU clock, exactly,
    /// whatever the clock: a clock whose period is not a whole nanosecond must not make time
    /// run slow, and a clock-speed change must not move time.
    /// </summary>
    [TestFixture]
    public class DeviceSchedulerTimeTests
    {
        // Records the time of every call.
        private sealed class TimeRecorder : ISchedulableDevice
        {
            public readonly List<long> Nanoseconds = new();

            public void Clock(in SchedulerTick tick)
            {
                Nanoseconds.Add(tick.EmulatedNanoseconds);
            }
        }

        [TestCase(85_000_000)]
        [TestCase(70_000_000)]
        [TestCase(110_000_000)]
        [TestCase(3_000_000)]
        public void OneSecondOfTicks_IsOneSecond(int clockHz)
        {
            DeviceScheduler scheduler = new DeviceScheduler(clockHz);
            Run(scheduler, clockHz);

            Assert.That(scheduler.CurrentTime.Nanoseconds, Is.EqualTo(1_000_000_000L),
                $"{clockHz} ticks at {clockHz} Hz are one second, whatever the tick's length in nanoseconds");
        }

        [Test]
        public void ADevice_SeesTheExactTime_OfEachCall()
        {
            // 85 MHz: a tick is 11.76 ns. A 1 kHz device is called every 85000 ticks, so its
            // calls come at whole milliseconds.
            DeviceScheduler scheduler = new DeviceScheduler(85_000_000);
            TimeRecorder device = new TimeRecorder();
            scheduler.RegisterDeviceByFrequency(device, 1000, "1 kHz");
            Run(scheduler, 85_000_000);

            Assert.That(device.Nanoseconds.Count, Is.GreaterThanOrEqualTo(1000));
            for (int i = 1; i < device.Nanoseconds.Count; i++)
            {
                Assert.That(device.Nanoseconds[i] - device.Nanoseconds[i - 1], Is.EqualTo(1_000_000L),
                    $"call {i} came {device.Nanoseconds[i] - device.Nanoseconds[i - 1]} ns after the one before");
            }
        }

        [Test]
        public void ClockSpeedChange_TimeCountsOnFromWhereItWas()
        {
            DeviceScheduler scheduler = new DeviceScheduler(85_000_000);
            Run(scheduler, 85_000_000);
            Assert.That(scheduler.CurrentTime.Nanoseconds, Is.EqualTo(1_000_000_000L));

            scheduler.UpdateCpuClockSpeed(50_000_000);
            Assert.That(scheduler.CurrentTime.Nanoseconds, Is.EqualTo(1_000_000_000L),
                "a clock-speed change does not move the time");

            Run(scheduler, 50_000_000);
            Assert.That(scheduler.CurrentTime.Nanoseconds, Is.EqualTo(2_000_000_000L));
        }

        [Test]
        public void NanosecondsAtTick_AheadOfNow_CountsAtTheCurrentRate()
        {
            DeviceScheduler scheduler = new DeviceScheduler(85_000_000);
            Run(scheduler, 1_000_003);
            long now = scheduler.CurrentTime.Nanoseconds;

            Assert.That(scheduler.NanosecondsAtTick(scheduler.CurrentTick), Is.EqualTo(now));
            // 1_000_003 + 83_999_997 ticks = 85_000_000 = one second.
            Assert.That(scheduler.NanosecondsAtTick(scheduler.CurrentTick + 83_999_997), Is.EqualTo(1_000_000_000L));
        }

        [Test]
        public void TicksToTime_AndBack_UseTheExactRate()
        {
            DeviceScheduler scheduler = new DeviceScheduler(85_000_000);

            Assert.That(scheduler.TicksToTime(85_000).Nanoseconds, Is.EqualTo(1_000_000L));
            Assert.That(scheduler.TimeToTicks(new EmuTime(1_000_000)), Is.EqualTo(85_000));
        }

        // Runs the scheduler on by a number of ticks, in instruction-sized uneven steps.
        private static void Run(DeviceScheduler scheduler, long ticks)
        {
            int[] steps = { 1, 4, 7, 2, 12, 3 };
            long done = 0;
            int i = 0;
            while (done < ticks)
            {
                int step = steps[i++ % steps.Length];
                if (step > ticks - done) step = (int)(ticks - done);
                scheduler.ProcessTicks(step);
                done += step;
            }
        }
    }
}
