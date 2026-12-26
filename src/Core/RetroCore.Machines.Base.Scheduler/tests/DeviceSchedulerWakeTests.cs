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
    /// <see cref="DeviceScheduler"/> with <see cref="IWakeableDevice"/>: a device that says how
    /// many of its clocks have nothing to do is not called for them, the call that ends a sleep
    /// stands for every clock skipped, and a wake hands over the clocks slept through.
    /// </summary>
    [TestFixture]
    public class DeviceSchedulerWakeTests
    {
        [TestCase(0L, 0L, 1e6, 0L)]
        [TestCase(5000L, 4000L, 1e6, 0L)]
        [TestCase(0L, 1_000_000L, 1e6, 997L)]
        [TestCase(0L, 3000L, 1e6, 0L)]
        [TestCase(0L, long.MaxValue, 1e6, IWakeableDevice.NoWorkUntilWoken)]
        public void Clocks_until_a_due_time_end_before_it(long now, long due, double hz, long clocks)
        {
            Assert.That(WakeClocks.Until(now, due, hz), Is.EqualTo(clocks));
        }

        [TestCase(0L, 1_000_000L, 1_000_000L)]
        [TestCase(999_999L, 1_000_000L, 1_000_000L)]
        [TestCase(1_000_000L, 1_000_000L, 2_000_000L)]
        [TestCase(12_345_678L, 1_000_000L, 13_000_000L)]
        public void The_next_look_is_on_a_whole_multiple_of_the_period(long now, long period, long due)
        {
            Assert.That(WakeClocks.NextLook(now, period), Is.EqualTo(due));
        }

        [Test]
        public void The_next_due_tick_is_the_sleeping_devices_wake_tick()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice device = new SleepyDevice { Answer = 99 };
            scheduler.RegisterDeviceByInterval(device, 1, "sleepy");
            scheduler.ProcessTicks(1);
            Assert.That(scheduler.NextDueTick, Is.EqualTo(101));
            scheduler.ProcessTicks(100);
            Assert.That(device.CallTicks[1], Is.EqualTo(101));
        }

        // 1 MHz: one tick is 1000 ns.
        private const double OneMhz = 1_000_000;

        /// <summary>
        /// A sleeping device whose answers the test sets; records every call.
        /// </summary>
        private sealed class SleepyDevice : IWakeableDevice
        {
            public DeviceWake? WakeCall;
            public DeviceWake? HostWakeCall;
            public double ClockHz;
            public long Answer;
            public long[]? Answers;
            public int AnswerIndex;
            public readonly List<long> CallTicks = new List<long>();
            public readonly List<long> CallClocks = new List<long>();
            public long TotalClocks;

            // When set, this device's clock wakes that device (it gives another device work).
            public SleepyDevice? WakesOnClock;

            // When set, the clock that wakes WakesOnClock then sets that device's Level to 1, the
            // way a chip changes another chip's input line after waking it.
            public bool RaisesLevel;

            // An input line the device reads on every clock, and what it read on each call.
            public int Level;
            public readonly List<int> CallLevels = new List<int>();

            public void AttachWake(DeviceWake wake, double clockHz)
            {
                WakeCall = wake;
                ClockHz = clockHz;
            }

            public void AttachHostWake(DeviceWake hostWake)
            {
                HostWakeCall = hostWake;
            }

            public long ClocksUntilWork()
            {
                if (Answers == null) return Answer;
                long answer = Answers[AnswerIndex];
                AnswerIndex = (AnswerIndex + 1) % Answers.Length;
                return answer;
            }

            public void Clock(in SchedulerTick tick)
            {
                CallTicks.Add(tick.CpuTick);
                CallClocks.Add(tick.Clocks);
                TotalClocks += tick.Clocks;
                CallLevels.Add(Level);
                if (WakesOnClock != null)
                {
                    SleepyDevice target = WakesOnClock;
                    WakesOnClock = null;
                    target.WakeCall!();
                    if (RaisesLevel) target.Level = 1;
                }
            }
        }

        private sealed class CountingDevice : ISchedulableDevice
        {
            public readonly List<long> CallTicks = new List<long>();

            public void Clock(in SchedulerTick tick) => CallTicks.Add(tick.CpuTick);
        }

        [Test]
        public void Register_GivesTheDeviceItsWakeAndItsClockRate()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice slow = new SleepyDevice();
            SleepyDevice tooFast = new SleepyDevice();

            scheduler.RegisterDeviceByFrequency(slow, 250_000, "slow");
            scheduler.RegisterDeviceByFrequency(tooFast, 4 * OneMhz, "faster than the tick");

            Assert.That(slow.WakeCall, Is.Not.Null);
            Assert.That(slow.ClockHz, Is.EqualTo(250_000).Within(1e-6));
            Assert.That(tooFast.ClockHz, Is.EqualTo(OneMhz).Within(1e-6), "clocked once per tick, so its clock is the tick");
        }

        [Test]
        public void NoWorkUntilWoken_IsNotCalledAgain()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");

            scheduler.ProcessTicks(1_000_000);

            Assert.That(dev.CallTicks.Count, Is.EqualTo(1), "called once, then asleep");
        }

        [Test]
        public void AnswerZero_StaysOnItsClock_LikeAnOrdinaryDevice()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = 0 };
            CountingDevice plain = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(dev, 300_000, "sleepy");
            scheduler.RegisterDeviceByFrequency(plain, 300_000, "plain");

            scheduler.ProcessTicks(100_000);

            Assert.That(dev.CallTicks, Is.EqualTo(plain.CallTicks));
        }

        [Test]
        public void SleepOfK_SkipsKClocks_AndTheNextCallStandsForKPlusOne()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answers = new long[] { 3, IWakeableDevice.NoWorkUntilWoken } };
            scheduler.RegisterDeviceByFrequency(dev, 250_000, "sleepy");   // a clock every 4 ticks

            scheduler.ProcessTicks(100);

            // Clocks on ticks 4, 8, 12, 16, 20: called on 4, then 8, 12 and 16 are skipped.
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 4, 20 }));
            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 4 }));
        }

        // The clock grid survives any pattern of sleeps: on a 3.33-tick clock a sleeper with a
        // changing answer gets as many clocks as an ordinary device, and every call lands on a
        // tick the ordinary device was called on.
        [Test]
        public void Sleeps_KeepTheExactClockGrid()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answers = new long[] { 0, 5, 1, 0, 17, 2, 0, 0, 9 } };
            CountingDevice plain = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(dev, 300_000, "sleepy");
            scheduler.RegisterDeviceByFrequency(plain, 300_000, "plain");

            scheduler.ProcessTicks(1_000_000);

            // The last sleep may still be running at the end; count what it would hand over.
            long lastCallTick = dev.CallTicks[dev.CallTicks.Count - 1];
            int plainUpToLastCall = 0;
            HashSet<long> plainTicks = new HashSet<long>();
            for (int i = 0; i < plain.CallTicks.Count; i++)
            {
                plainTicks.Add(plain.CallTicks[i]);
                if (plain.CallTicks[i] <= lastCallTick) plainUpToLastCall++;
            }
            Assert.That(dev.TotalClocks, Is.EqualTo(plainUpToLastCall));
            for (int i = 0; i < dev.CallTicks.Count; i++)
            {
                Assert.That(plainTicks.Contains(dev.CallTicks[i]), Is.True, $"call {i} on tick {dev.CallTicks[i]} is off the clock grid");
            }
            Assert.That(dev.CallTicks.Count, Is.LessThan(plain.CallTicks.Count / 2));
        }

        [Test]
        public void Wake_HandsOverTheClocksSleptThrough_ThenTheNextClockFollows()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            scheduler.ProcessTicks(500);

            dev.WakeCall!();
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1, 500 }), "the catch-up call comes at once");
            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 499 }), "clocks 2 to 500");

            scheduler.ProcessTicks(10);
            Assert.That(dev.CallTicks[2], Is.EqualTo(501));
            Assert.That(dev.CallClocks[2], Is.EqualTo(1));
            Assert.That(dev.CallTicks.Count, Is.EqualTo(3), "asked after clock 501, asleep again");
        }

        [Test]
        public void HostWake_FromAnotherThread_OnlyRingsTheBell_TheNextTickWakesTheDevice()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            Assert.That(dev.HostWakeCall, Is.Not.Null, "registration gives the host wake");
            scheduler.ProcessTicks(500);
            Assert.That(scheduler.Bell.IsRung, Is.False);

            System.Threading.Thread host = new System.Threading.Thread(() => dev.HostWakeCall!());
            host.Start();
            host.Join();
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1 }), "the host thread called nothing");
            Assert.That(scheduler.Bell.IsRung, Is.True, "the bell rang");

            scheduler.ProcessTicks(1);
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1, 500, 501 }), "woken at the tick the machine thread saw it, as a wake from the CPU");
            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 499, 1 }));
        }

        [Test]
        public void HostWake_WorksOnThePerCycleTickToo()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            for (int i = 0; i < 50; i++) scheduler.ProcessTick();
            dev.HostWakeCall!();
            scheduler.ProcessTick();
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1, 50, 51 }));
        }

        [Test]
        public void HostWakes_InABurst_WakeTheDeviceOnce_AndRingOnce()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            scheduler.ProcessTicks(100);
            for (int i = 0; i < 5; i++) dev.HostWakeCall!();
            Assert.That(scheduler.Bell.Rings, Is.EqualTo(1));
            scheduler.ProcessTicks(10);
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1, 100, 101 }));

            // Taken: the next host wake queues it and rings again.
            Assert.That(scheduler.Bell.TakeRung(), Is.True);
            dev.HostWakeCall!();
            Assert.That(scheduler.Bell.Rings, Is.EqualTo(2));
            scheduler.ProcessTicks(1);
            Assert.That(dev.CallTicks.Count, Is.EqualTo(5), "catch-up at 110, then clock 111");
        }

        [Test]
        public void HostWake_AfterUnregister_CallsNothing()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            scheduler.ProcessTicks(10);
            scheduler.UnregisterDevice(dev);
            dev.HostWakeCall!();
            scheduler.ProcessTicks(10);
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1 }));
        }

        [Test]
        public void Wake_BeforeTheFirstSkippedClock_MakesNoCatchUpCall()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answers = new long[] { IWakeableDevice.NoWorkUntilWoken, IWakeableDevice.NoWorkUntilWoken } };
            scheduler.RegisterDeviceByFrequency(dev, 250_000, "sleepy");   // a clock every 4 ticks
            scheduler.ProcessTicks(6);                                      // called on 4

            dev.WakeCall!();
            scheduler.ProcessTicks(10);

            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 4, 8 }));
            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 1 }));
        }

        [Test]
        public void Wake_InTheMiddleOfAFiniteSleep_HandsOverOnlyThePassedClocks()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answers = new long[] { 10, IWakeableDevice.NoWorkUntilWoken, IWakeableDevice.NoWorkUntilWoken } };
            scheduler.RegisterDeviceByFrequency(dev, 250_000, "sleepy");   // a clock every 4 ticks
            scheduler.ProcessTicks(21);                                     // called on 4, asleep to 48

            dev.WakeCall!();
            scheduler.ProcessTicks(100);

            // Clocks 8, 12, 16 and 20 had passed; 24 is the next.
            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 4, 21, 24 }));
            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 4, 1 }));
        }

        [Test]
        public void Wake_WhileAwake_DoesNothing()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = 0 };
            scheduler.RegisterDeviceByFrequency(dev, 250_000, "sleepy");
            scheduler.ProcessTicks(10);

            dev.WakeCall!();
            scheduler.ProcessTicks(10);

            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 4, 8, 12, 16, 20 }));
        }

        [Test]
        public void Wake_FromItsOwnClock_DoesNotCallItAgain()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            dev.WakesOnClock = dev;
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");

            scheduler.ProcessTicks(100);

            Assert.That(dev.CallTicks.Count, Is.EqualTo(1));
        }

        [Test]
        public void Wake_WorksOnThePerCycleTickToo()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            for (int i = 0; i < 50; i++) scheduler.ProcessTick();

            dev.WakeCall!();
            scheduler.ProcessTick();

            Assert.That(dev.CallTicks, Is.EqualTo(new long[] { 1, 50, 51 }));
            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 49, 1 }));
        }

        [Test]
        public void Wake_FromAnotherDevicesClock_IsNotLost()
        {
            // The sleeper is first in the list: the scan has passed it when the second device's
            // clock wakes it, so its next clock must survive the end of the scan.
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice sleeper = new SleepyDevice { Answers = new long[] { IWakeableDevice.NoWorkUntilWoken, IWakeableDevice.NoWorkUntilWoken } };
            SleepyDevice waker = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(sleeper, OneMhz, "sleeper");
            scheduler.RegisterDeviceByFrequency(waker, OneMhz, "waker");
            scheduler.ProcessTicks(100);                // both called on tick 1, both asleep

            waker.WakeCall!();                          // waker: catch-up on 100, then clock 101
            waker.WakesOnClock = sleeper;               // its clock on 101 wakes the sleeper
            scheduler.ProcessTicks(100);

            Assert.That(waker.CallTicks, Is.EqualTo(new long[] { 1, 100, 101 }));
            Assert.That(waker.CallClocks, Is.EqualTo(new long[] { 1, 99, 1 }));
            Assert.That(sleeper.CallTicks, Is.EqualTo(new long[] { 1, 101, 102 }), "woken on 101: clocks 2 to 101 at once, then 102");
            Assert.That(sleeper.CallClocks, Is.EqualTo(new long[] { 1, 100, 1 }));
        }

        [Test]
        public void Wake_FromADeviceEarlierInThePass_LeavesThisTicksClockToThePass()
        {
            // The waker is first in the list, as the timer is before the speaker on the PC/AT:
            // its clock on 101 wakes the sleeper and then changes the sleeper's input. Clocked
            // on every clock, the sleeper would take its clock of 101 after that change, further
            // down the same pass. So the wake hands over clocks 2 to 100 only, and the pass then
            // clocks 101 with the new input.
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice waker = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            SleepyDevice sleeper = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(waker, OneMhz, "waker");
            scheduler.RegisterDeviceByFrequency(sleeper, OneMhz, "sleeper");
            scheduler.ProcessTicks(100);                // both called on tick 1, both asleep

            waker.WakeCall!();                          // waker: catch-up on 100, then clock 101
            waker.WakesOnClock = sleeper;               // its clock on 101 wakes the sleeper
            waker.RaisesLevel = true;                   // and then raises the sleeper's input
            scheduler.ProcessTicks(100);

            Assert.That(waker.CallTicks, Is.EqualTo(new long[] { 1, 100, 101 }));
            Assert.That(sleeper.CallTicks, Is.EqualTo(new long[] { 1, 101, 101 }), "the wake's catch-up on 101, then 101's own clock in the pass");
            Assert.That(sleeper.CallClocks, Is.EqualTo(new long[] { 1, 99, 1 }), "clocks 2 to 100 slept through, then clock 101");
            Assert.That(sleeper.CallLevels, Is.EqualTo(new int[] { 0, 0, 1 }), "clock 101 sees the input the waker set on 101");
        }

        [Test]
        public void Wake_AfterUnregister_CallsNothing()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            CountingDevice other = new CountingDevice();
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            scheduler.RegisterDeviceByFrequency(other, 1_000, "other");
            scheduler.ProcessTicks(10);
            scheduler.UnregisterDevice(dev);

            dev.WakeCall!();
            scheduler.ProcessTicks(10);

            Assert.That(dev.CallTicks.Count, Is.EqualTo(1));
        }

        [Test]
        public void ClockSpeedChange_HandsOverThePassedClocks_AndTheNewRate()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, 250_000, "sleepy");   // a clock every 4 ticks
            scheduler.ProcessTicks(40);                                     // called on 4

            scheduler.UpdateCpuClockSpeed(2 * OneMhz);

            Assert.That(dev.CallClocks, Is.EqualTo(new long[] { 1, 9 }), "clocks 8 to 40 on the old grid");
            Assert.That(dev.ClockHz, Is.EqualTo(250_000).Within(1e-6), "same device rate, now 8 ticks a clock");
        }

        [Test]
        public void ResetScheduling_CallsASleeperAgain()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            SleepyDevice dev = new SleepyDevice { Answer = IWakeableDevice.NoWorkUntilWoken };
            scheduler.RegisterDeviceByFrequency(dev, OneMhz, "sleepy");
            scheduler.ProcessTicks(10);

            scheduler.ResetScheduling();
            scheduler.ProcessTicks(10);

            Assert.That(dev.CallTicks.Count, Is.EqualTo(2));
            Assert.That(dev.CallClocks[1], Is.EqualTo(1));
        }
    }
}
