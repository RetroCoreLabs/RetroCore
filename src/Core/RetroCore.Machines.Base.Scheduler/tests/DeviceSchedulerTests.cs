//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Scheduler.Tests
{
    [TestFixture]
    public class DeviceSchedulerTests
    {
        /// <summary>
        /// Test double — counts how many times Clock was called, captures the last
        /// tick payload. No LINQ, no allocations in the hot path.
        /// </summary>
        private sealed class CountingDevice : ISchedulableDevice
        {
            public int ClockCount;
            public long LastEmulatedNanoseconds;
            public long LastCpuTick;

            public void Clock(in SchedulerTick tick)
            {
                ClockCount++;
                LastEmulatedNanoseconds = tick.EmulatedNanoseconds;
                LastCpuTick = tick.CpuTick;
            }
        }

        [Test]
        public void NoDevicesRegistered_ProcessTick_IsZeroCost_AndDoesNotThrow()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            int before = DeviceScheduler.DebugProcessTickCallCount;
            for (int i = 0; i < 10_000; i++)
            {
                scheduler.ProcessTick();
            }
            int after = DeviceScheduler.DebugProcessTickCallCount;
            Assert.That(after - before, Is.EqualTo(10_000));
            Assert.That(scheduler.DeviceCount, Is.EqualTo(0));
            Assert.That(scheduler.HasDevices, Is.False);
        }

        [Test]
        public void Device50Hz_At_1MHz_FiresEvery20000Ticks()
        {
            // 1 MHz CPU, 50 Hz device → tick interval = 20_000.
            // Over 1_000_000 ticks, device should fire exactly 50 times.
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(dev, 50, "Test50Hz");

            for (int i = 0; i < 1_000_000; i++)
            {
                scheduler.ProcessTick();
            }

            Assert.That(dev.ClockCount, Is.EqualTo(50));
            Assert.That(scheduler.DeviceCount, Is.EqualTo(1));
        }

        /// <summary>
        /// The batch <c>ProcessTicks(N)</c> must be bit-for-bit equivalent to N per-cycle
        /// <c>ProcessTick()</c> calls — same total ticks, same device fire count, same last
        /// fire tick and timestamp — even when the batches are irregular (as instruction
        /// cycle counts are). This is what lets the machine call it once per instruction.
        /// </summary>
        /// <summary>
        /// A device due on the very tick a batch ends on is clocked by that batch, not by the next one.
        /// </summary>
        [Test]
        public void ProcessTicks_DeviceDueOnTheLastTick_IsClockedInTheSameCall()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1000);
            CountingDevice device = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(device, 100, "Every10");
            scheduler.ProcessTicks(10);
            int first = device.ClockCount;
            scheduler.ProcessTicks(9);
            Assert.That(device.ClockCount, Is.EqualTo(first), "nothing is due on ticks 11 to 19");
            scheduler.ProcessTicks(1);
            Assert.That(device.ClockCount, Is.EqualTo(first + 1), "the device is due on tick 20");
            Assert.That(device.LastCpuTick, Is.EqualTo(20));
        }

        /// <summary>
        /// Time goes on, and nothing is clocked, when the last device has been taken off or the counts
        /// were reset with no device registered.
        /// </summary>
        [Test]
        public void ProcessTicks_WithoutDevices_OnlyCountsTicks()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1000);
            scheduler.ProcessTicks(7);
            Assert.That(scheduler.CurrentTick, Is.EqualTo(7), "before any device");

            CountingDevice device = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(device, 1000, "EveryTick");
            scheduler.ProcessTicks(3);
            int clocked = device.ClockCount;
            Assert.That(scheduler.UnregisterDevice(device), Is.True);
            scheduler.ProcessTicks(5);
            scheduler.ProcessTicks(5);
            Assert.That(scheduler.CurrentTick, Is.EqualTo(20), "after the last device was taken off");
            Assert.That(device.ClockCount, Is.EqualTo(clocked));

            scheduler.ResetScheduling();
            scheduler.ProcessTicks(4);
            Assert.That(scheduler.CurrentTick, Is.EqualTo(4), "after a reset");
        }

        [Test]
        public void ProcessTicks_Batch_IsEquivalentTo_PerCycle_ProcessTick()
        {
            DeviceScheduler a = new DeviceScheduler(6_000_000);   // 6 MHz CPU
            DeviceScheduler b = new DeviceScheduler(6_000_000);
            CountingDevice da = new CountingDevice();
            CountingDevice db = new CountingDevice();
            a.RegisterDeviceByFrequency(da, 1_193_182, "PIT");    // ~5-tick interval
            b.RegisterDeviceByFrequency(db, 1_193_182, "PIT");

            // Irregular batch sizes standing in for per-instruction cycle counts.
            int[] batches = { 1, 7, 3, 12, 1, 5, 9, 2, 18, 4, 6, 1, 10, 3, 8, 2, 15, 1 };
            int total = 0;
            for (int i = 0; i < batches.Length; i++) total += batches[i];

            for (int i = 0; i < total; i++) a.ProcessTick();      // cycle by cycle
            for (int i = 0; i < batches.Length; i++) b.ProcessTicks(batches[i]); // batched

            Assert.That(b.CurrentTick, Is.EqualTo(a.CurrentTick), "tick count must match");
            Assert.That(db.ClockCount, Is.EqualTo(da.ClockCount), "device fire count must match");
            Assert.That(db.LastCpuTick, Is.EqualTo(da.LastCpuTick), "last fire tick must match");
            Assert.That(db.LastEmulatedNanoseconds, Is.EqualTo(da.LastEmulatedNanoseconds), "last fire timestamp must match");
        }

        [Test]
        public void Device_RegisteredByInterval_FiresAtExactInterval()
        {
            // Explicit tickInterval = 100. Over 1000 ticks → 10 fires.
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByInterval(dev, 100, "Every100Ticks");

            for (int i = 0; i < 1000; i++)
            {
                scheduler.ProcessTick();
            }

            Assert.That(dev.ClockCount, Is.EqualTo(10));
        }

        [Test]
        public void TwoDevices_DifferentFrequencies_FireIndependently()
        {
            // 1 MHz CPU. 50 Hz → every 20_000. 100 Hz → every 10_000.
            // Over 1_000_000 ticks → 50 and 100 fires respectively.
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev50 = new CountingDevice();
            CountingDevice dev100 = new CountingDevice();

            scheduler.RegisterDeviceByFrequency(dev50, 50, "Dev50");
            scheduler.RegisterDeviceByFrequency(dev100, 100, "Dev100");

            for (int i = 0; i < 1_000_000; i++)
            {
                scheduler.ProcessTick();
            }

            Assert.That(dev50.ClockCount, Is.EqualTo(50));
            Assert.That(dev100.ClockCount, Is.EqualTo(100));
        }

        [Test]
        public void ResetScheduling_ZeroesTick_And_ReschedulesAllDevices()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByInterval(dev, 100, "ResetTest");

            // Run 500 ticks → 5 fires.
            for (int i = 0; i < 500; i++)
            {
                scheduler.ProcessTick();
            }
            Assert.That(dev.ClockCount, Is.EqualTo(5));
            Assert.That(scheduler.CurrentTick, Is.EqualTo(500));

            scheduler.ResetScheduling();

            Assert.That(scheduler.CurrentTick, Is.EqualTo(0));
            Assert.That(scheduler.CurrentTime, Is.EqualTo(EmuTime.Zero));

            // After reset, next fire should be at tick 100.
            for (int i = 0; i < 99; i++)
            {
                scheduler.ProcessTick();
            }
            Assert.That(dev.ClockCount, Is.EqualTo(5), "No additional fires before tick 100 post-reset");

            scheduler.ProcessTick(); // tick 100
            Assert.That(dev.ClockCount, Is.EqualTo(6), "One fire at tick 100 post-reset");
        }

        [Test]
        public void UpdateCpuClockSpeed_RecalculatesIntervals_PreservingDeviceFrequency()
        {
            // Start at 1 MHz, register a 50 Hz device → interval 20_000.
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(dev, 50, "FreqChangeTest");

            // Bump CPU to 2 MHz. A 50 Hz device should now use interval 40_000.
            scheduler.UpdateCpuClockSpeed(2_000_000);

            // Run 2_000_000 ticks at 2 MHz → still 50 fires (one emulated second).
            for (int i = 0; i < 2_000_000; i++)
            {
                scheduler.ProcessTick();
            }

            Assert.That(dev.ClockCount, Is.EqualTo(50));
            Assert.That(scheduler.CpuClockSpeed, Is.EqualTo(2_000_000).Within(0.001));
        }

        [Test]
        public void UnregisterDevice_RemovesFromList_ReturnsTrue_SecondCallReturnsFalse()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByInterval(dev, 100, "LifecycleTest");

            Assert.That(scheduler.DeviceCount, Is.EqualTo(1));
            Assert.That(scheduler.UnregisterDevice(dev), Is.True);
            Assert.That(scheduler.DeviceCount, Is.EqualTo(0));
            Assert.That(scheduler.UnregisterDevice(dev), Is.False);
        }

        [Test]
        public void RegisterDeviceByFrequency_At_890kHz_With_50Hz_UsesInterval_17800()
        {
            // Hand-verified: round(890_000 / 50) = 17_800.
            // 10 emulated seconds = 8_900_000 ticks → 500 fires.
            DeviceScheduler scheduler = new DeviceScheduler(890_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(dev, 50, "Dragon50Hz");

            for (int i = 0; i < 8_900_000; i++)
            {
                scheduler.ProcessTick();
            }

            Assert.That(dev.ClockCount, Is.EqualTo(500));
        }

        /// <summary>
        /// A device whose rate is not a whole number of ticks fires at exactly that rate on
        /// average: the fraction is carried from firing to firing (1, 1, 1, 2, 1, 1, 1, 2 ticks
        /// for an interval of 1.25). Rounding the interval to whole ticks made a 783.36 kHz VIA
        /// on a 979.2 kHz tick run 25 percent fast, and the Macintosh ROM's timer-measured floppy
        /// speed came out wrong by that much.
        /// </summary>
        [Test]
        public void Device_WithFractionalInterval_FiresAtItsExactAverageRate()
        {
            DeviceScheduler scheduler = new DeviceScheduler(979_200);   // tick = 7.8336 MHz / 8
            CountingDevice via = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(via, 783_360, "VIA");  // 1.25 ticks per firing

            for (int i = 0; i < 979_200; i++) scheduler.ProcessTick();  // one second
            Assert.That(via.ClockCount, Is.EqualTo(783_360), "one second of ticks must give exactly the device's frequency in firings");

            // The batch path keeps the same count.
            DeviceScheduler batch = new DeviceScheduler(979_200);
            CountingDevice via2 = new CountingDevice();
            batch.RegisterDeviceByFrequency(via2, 783_360, "VIA");
            for (int i = 0; i < 979_200 / 7; i++) batch.ProcessTicks(7);
            batch.ProcessTicks(979_200 % 7);
            Assert.That(via2.ClockCount, Is.EqualTo(783_360));

            // Faster than the tick: once per tick, never more.
            DeviceScheduler fast = new DeviceScheduler(1_000);
            CountingDevice quick = new CountingDevice();
            fast.RegisterDeviceByFrequency(quick, 5_000, "quick");
            for (int i = 0; i < 1_000; i++) fast.ProcessTick();
            Assert.That(quick.ClockCount, Is.EqualTo(1_000));
        }

        [Test]
        public void TickCounter_CrossesInt32Boundary_DevicesKeepFiring()
        {
            // REGRESSION: the free-running CPU-tick counter used to be a 32-bit int.
            // At multi-MHz clocks it overflowed in minutes (a 6 MHz AT wraps int.MaxValue
            // in ~6 minutes); once it wrapped negative the "nothing due yet" fast-path in
            // ProcessTick stayed permanently true and NO device ever fired again — the
            // machine froze. With a 64-bit counter, advancing PAST the old 2^31 boundary
            // must still fire devices at the correct cadence.
            const long boundary = 2_147_483_647L;   // int.MaxValue
            const int interval = 1_000_000;          // device fires every 1,000,000 ticks

            DeviceScheduler scheduler = new DeviceScheduler(6_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByInterval(dev, interval, "OverflowProbe");

            // Advance to ~3 billion ticks — well past int.MaxValue — using the batch API
            // in chunks that each fit an int argument.
            const long total = 3_000_000_000L;
            long advanced = 0;
            while (advanced < total)
            {
                int chunk = (int)System.Math.Min(1_000_000_000L, total - advanced);
                scheduler.ProcessTicks(chunk);
                advanced += chunk;
            }

            // The counter is past the old 32-bit wrap point (proves it is 64-bit)...
            Assert.That(scheduler.CurrentTick, Is.GreaterThan(boundary), "tick counter must exceed int.MaxValue without wrapping");
            Assert.That(scheduler.CurrentTick, Is.EqualTo(total));
            // ...and the device fired on every interval across the boundary, not stopping at ~2^31.
            Assert.That(dev.ClockCount, Is.EqualTo((int)(total / interval)), "device must keep firing past the 32-bit boundary");
            Assert.That(dev.LastCpuTick, Is.GreaterThan(boundary), "last fire tick must be past int.MaxValue");
        }

        [Test]
        public void SchedulerTick_PayloadHasCorrectCpuTickAndNanoseconds()
        {
            // 1 MHz CPU → 1000 ns per tick.
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            scheduler.RegisterDeviceByInterval(dev, 100, "PayloadTest");

            for (int i = 0; i < 100; i++)
            {
                scheduler.ProcessTick();
            }

            Assert.That(dev.ClockCount, Is.EqualTo(1));
            Assert.That(dev.LastCpuTick, Is.EqualTo(100));
            Assert.That(dev.LastEmulatedNanoseconds, Is.EqualTo(100_000L));
        }

        [Test]
        public void RegisterDeviceByInterval_WithZeroInterval_Throws()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            Assert.That(() => scheduler.RegisterDeviceByInterval(dev, 0),
                Throws.ArgumentException);
        }

        [Test]
        public void RegisterDeviceByFrequency_WithZeroFrequency_Throws()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            CountingDevice dev = new CountingDevice();
            Assert.That(() => scheduler.RegisterDeviceByFrequency(dev, 0),
                Throws.ArgumentException);
        }

        [Test]
        public void Constructor_WithZeroClockSpeed_Throws()
        {
            Assert.That(() => new DeviceScheduler(0), Throws.ArgumentException);
            Assert.That(() => new DeviceScheduler(-1), Throws.ArgumentException);
        }

        [Test]
        public void GetScheduledDeviceInfo_WithNoDevices_ReturnsNoDevicesMessage()
        {
            DeviceScheduler scheduler = new DeviceScheduler(1_000_000);
            System.Collections.Generic.List<string> info = scheduler.GetScheduledDeviceInfo();
            Assert.That(info.Count, Is.EqualTo(1));
            Assert.That(info[0], Is.EqualTo("No devices scheduled"));
        }
    }
}
