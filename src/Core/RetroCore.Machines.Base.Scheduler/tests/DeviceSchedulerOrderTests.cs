//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Scheduler.Tests
{
    /// <summary>
    /// The order <see cref="DeviceScheduler"/> calls its devices in, and how many calls each gets:
    /// devices due on the same tick are called in the order they were registered, whatever kept
    /// them apart before (a sleep, a fractional interval, a wake from another device, a late
    /// registration). The long trace below was recorded with the scheduler that looked at every
    /// device on every due tick (before 2026-12-03); the scheduler that keeps its devices sorted by
    /// their next tick must give the same calls, in the same order, with the same clock counts.
    /// </summary>
    [TestFixture]
    public class DeviceSchedulerOrderTests
    {
        // 1 MHz: one tick is 1000 ns.
        private const double OneMhz = 1_000_000;

        // FNV-1a, 64 bits.
        private const ulong FnvOffset = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        [Test]
        public void Devices_due_on_the_same_tick_are_called_in_registration_order()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            List<string> calls = new List<string>();
            Probe slow = new Probe("slow", calls);
            Probe fast = new Probe("fast", calls);
            Probe third = new Probe("third", calls);

            // Due on ticks 6, 12 (slow), 2, 4, 6, ... (fast), 3, 6, 9, 12 (third).
            scheduler.RegisterDeviceByInterval(slow, 6, "slow");
            scheduler.RegisterDeviceByInterval(fast, 2, "fast");
            scheduler.RegisterDeviceByInterval(third, 3, "third");
            scheduler.ProcessTicks(12);

            Assert.That(calls, Is.EqualTo(new[]
            {
                "fast@2", "third@3", "fast@4",
                "slow@6", "fast@6", "third@6",
                "fast@8", "third@9", "fast@10",
                "slow@12", "fast@12", "third@12",
            }));
        }

        [Test]
        public void A_device_woken_by_an_earlier_device_takes_this_ticks_clock_after_it()
        {
            // The waker is first in the list, the sleeper after it: the sleeper's clock of the tick
            // of the wake is left to the pass, so it comes right after the waker, on that tick, and
            // before the device registered after the sleeper.
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            List<string> calls = new List<string>();
            Probe waker = new Probe("waker", calls);
            Sleeper sleeper = new Sleeper("sleeper", calls) { Answers = new[] { IWakeableDevice.NoWorkUntilWoken } };
            Probe last = new Probe("last", calls);
            scheduler.RegisterDeviceByInterval(waker, 5, "waker");
            scheduler.RegisterDeviceByInterval(sleeper, 1, "sleeper");
            scheduler.RegisterDeviceByInterval(last, 5, "last");
            waker.WakesOnTick = 5;
            waker.Target = sleeper;

            scheduler.ProcessTicks(6);

            // Tick 1: the sleeper's first clock, then asleep. Tick 5: the waker wakes it; clocks 2
            // to 4 are handed over in the wake itself, clock 5 comes in the pass, after the waker
            // and before "last". It is asked again after that clock and goes back to sleep.
            Assert.That(calls, Is.EqualTo(new[]
            {
                "sleeper@1x1",
                "waker@5", "sleeper@5x3", "sleeper@5x1", "last@5",
            }));
        }

        [Test]
        public void A_device_woken_by_a_later_device_takes_no_second_clock_on_that_tick()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            List<string> calls = new List<string>();
            Sleeper sleeper = new Sleeper("sleeper", calls) { Answers = new[] { IWakeableDevice.NoWorkUntilWoken } };
            Probe waker = new Probe("waker", calls);
            scheduler.RegisterDeviceByInterval(sleeper, 1, "sleeper");
            scheduler.RegisterDeviceByInterval(waker, 5, "waker");
            waker.WakesOnTick = 5;
            waker.Target = sleeper;

            scheduler.ProcessTicks(7);

            // The wake at tick 5 hands over clocks 2 to 5 (its place in the list has gone by),
            // and the next clock is tick 6.
            Assert.That(calls, Is.EqualTo(new[] { "sleeper@1x1", "waker@5", "sleeper@5x4", "sleeper@6x1" }));
        }

        [Test]
        public void A_device_registered_late_fires_at_once_then_on_the_next_tick()
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            List<string> calls = new List<string>();
            Probe early = new Probe("early", calls);
            Probe late = new Probe("late", calls);
            scheduler.RegisterDeviceByInterval(early, 4, "early");
            scheduler.ProcessTicks(10);
            calls.Clear();

            // Its first tick (4, counted from tick 0) has gone by. A registration makes the next
            // step look at every device at once, on the tick the scheduler stands on (10): the new
            // device fires there, its next due time (8) has gone by too, so it is put on the next
            // tick (11), and from there every 4 ticks.
            scheduler.RegisterDeviceByInterval(late, 4, "late");
            scheduler.ProcessTicks(10);

            Assert.That(calls, Is.EqualTo(new[] { "late@10", "late@11", "early@12", "late@15", "early@16", "late@19", "early@20" }));
        }

        /// <summary>
        /// A long run of every kind of scheduling at once, recorded call for call: plain devices on
        /// whole and fractional intervals, sleeping devices with changing answers, wakes from a
        /// device earlier in the list and from one later in it, wakes from outside a pass, a device
        /// registered, one taken off and one registered again with a new rate during the run, a
        /// change of the CPU clock and a reset, driven by one-tick and many-tick steps. The digest
        /// and the counts were recorded with the scheduler before 2026-12-03.
        /// </summary>
        [Test]
        public void A_mixed_run_gives_the_recorded_calls_in_the_recorded_order()
        {
            Trace trace = RunMixedTrace();
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture, "digest 0x{0:X16}, calls {1}, clocks {2}", trace.Digest, trace.Calls, trace.Clocks));
            Assert.That(trace.Calls, Is.EqualTo(RecordedCalls), "number of device calls");
            Assert.That(trace.Clocks, Is.EqualTo(RecordedClocks), "clocks handed to the devices");
            Assert.That(trace.Digest, Is.EqualTo(RecordedDigest), "order, ticks, times and clock counts of every call");
        }

        // Recorded with the scheduler before 2026-12-03 (it looked at every device on every due tick).
        private const long RecordedCalls = 148346;
        private const long RecordedClocks = 172571;
        private const ulong RecordedDigest = 0xD75E21D96CDF6FDCUL;

        /// <summary>
        /// How long a tick takes with 8 devices due on every tick among 50 (the shape of a TK5 run
        /// with eight busy 3705s), and with the 8 asleep. Prints nanoseconds per tick; not a pass or
        /// fail test.
        /// </summary>
        [Test]
        [Explicit("A timing: prints host nanoseconds per scheduler tick. About 10 seconds.")]
        public void Time_eight_busy_devices_among_fifty()
        {
            TimeShape(busy: 8, total: 50, ticks: 100_000_000, label: "8 busy of 50");
            TimeShape(busy: 0, total: 50, ticks: 100_000_000, label: "0 busy of 50");
            TimeShape(busy: 1, total: 50, ticks: 100_000_000, label: "1 busy of 50");
        }

        private static void TimeShape(int busy, int total, int ticks, string label)
        {
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);
            Nop[] devices = new Nop[total];
            for (int i = 0; i < total; i++)
            {
                devices[i] = new Nop();

                // The busy ones spread through the list; the rest on long intervals (timers, a disk).
                bool isBusy = i % (total / (busy == 0 ? total : busy)) == 0 && i / (total / (busy == 0 ? total : busy)) < busy && busy > 0;
                scheduler.RegisterDeviceByInterval(devices[i], isBusy ? 1 : 1000 + (i * 37), "d" + i.ToString(CultureInfo.InvariantCulture));
            }

            scheduler.ProcessTicks(1000);
            Stopwatch watch = Stopwatch.StartNew();
            for (int i = 0; i < ticks; i++) scheduler.ProcessTick();
            watch.Stop();
            long calls = 0;
            for (int i = 0; i < total; i++) calls += devices[i].Calls;
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture, "TIMING {0}: {1:F2} ns per tick ({2:N0} ticks, {3:N0} device calls, {4:F2} s)",
                label, watch.Elapsed.TotalMilliseconds * 1e6 / ticks, ticks, calls, watch.Elapsed.TotalSeconds));
        }

        /// <summary>The mixed run: see <see cref="A_mixed_run_gives_the_recorded_calls_in_the_recorded_order"/>.</summary>
        internal static Trace RunMixedTrace()
        {
            Trace trace = new Trace();
            DeviceScheduler scheduler = new DeviceScheduler(OneMhz);

            Probe a = new Probe("a", trace);                                                                    // every tick
            Probe b = new Probe("b", trace);                                                                    // 2.5 ticks
            Sleeper c = new Sleeper("c", trace) { Answers = new[] { 0L, 3L, 0L, IWakeableDevice.NoWorkUntilWoken, 1L, 0L, 7L } };
            Probe d = new Probe("d", trace);                                                                    // 7 ticks; wakes c (earlier) and e (later)
            Sleeper e = new Sleeper("e", trace) { Answers = new[] { 5L, 0L, 2L, IWakeableDevice.NoWorkUntilWoken } };
            Probe f = new Probe("f", trace);                                                                    // 3.0000003 ticks
            Sleeper g = new Sleeper("g", trace) { Answers = new[] { 2L, IWakeableDevice.NoWorkUntilWoken, 0L } };   // registered late
            Probe h = new Probe("h", trace);                                                                    // 1.75 ticks, registered late

            scheduler.RegisterDeviceByInterval(a, 1, "a");
            scheduler.RegisterDeviceByFrequency(b, OneMhz / 2.5, "b");
            scheduler.RegisterDeviceByFrequency(c, OneMhz / 1.5, "c");
            scheduler.RegisterDeviceByInterval(d, 7, "d");
            scheduler.RegisterDeviceByInterval(e, 2, "e");
            scheduler.RegisterDeviceByFrequency(f, OneMhz / 3.0000003, "f");
            d.WakeEvery = new[] { c, e };

            // A small LCG drives the step sizes and the outside wakes, the same on every run.
            uint seed = 12345;
            for (int step = 0; step < 6000; step++)
            {
                seed = (seed * 1103515245) + 12345;
                uint r = (seed >> 16) & 0x7FFF;
                if ((r & 3) == 0) scheduler.ProcessTick();
                else scheduler.ProcessTicks((int)(r % 23) + 1);

                if (r % 97 == 0) e.WakeCall?.Invoke();       // the CPU reads a register of e
                if (r % 131 == 0) c.WakeCall?.Invoke();      // and of c
                if (r % 61 == 0) g.WakeCall?.Invoke();

                if (step == 1000) scheduler.RegisterDeviceByInterval(g, 3, "g");
                if (step == 1500) scheduler.RegisterDeviceByFrequency(h, OneMhz / 1.75, "h");
                if (step == 2000) scheduler.UnregisterDevice(b);
                if (step == 2500) scheduler.RegisterDeviceByInterval(d, 5, "d again");     // replaces d in its place
                if (step == 3000) scheduler.UpdateCpuClockSpeed(OneMhz * 1.5);
                if (step == 4000) scheduler.ResetScheduling();
                if (step == 4500) scheduler.RegisterDeviceByFrequency(b, OneMhz, "b again"); // at the end of the list now
            }

            return trace;
        }

        /// <summary>What the devices saw: a digest of every call in order, and the totals.</summary>
        internal sealed class Trace
        {
            public ulong Digest = FnvOffset;
            public long Calls;
            public long Clocks;

            public void Add(string name, in SchedulerTick tick)
            {
                Calls++;
                Clocks += tick.Clocks;
                for (int i = 0; i < name.Length; i++) Mix(name[i]);
                Mix((ulong)tick.CpuTick);
                Mix((ulong)tick.EmulatedNanoseconds);
                Mix((ulong)tick.Clocks);
            }

            private void Mix(ulong value)
            {
                for (int i = 0; i < 8; i++)
                {
                    Digest ^= (value >> (i * 8)) & 0xFF;
                    Digest *= FnvPrime;
                }
            }
        }

        /// <summary>A device that does nothing but count its calls.</summary>
        private sealed class Nop : ISchedulableDevice
        {
            public long Calls;

            public void Clock(in SchedulerTick tick) => Calls++;
        }

        /// <summary>
        /// A plain test device: clocked on every interval. Writes each call to a list ("name@tick")
        /// or a trace, and may wake sleeping devices from its clock.
        /// </summary>
        internal class Probe : ISchedulableDevice
        {
            private readonly string _name;
            private readonly List<string>? _calls;
            private readonly Trace? _trace;

            public Probe(string name, List<string> calls)
            {
                _name = name;
                _calls = calls;
            }

            public Probe(string name, Trace trace)
            {
                _name = name;
                _trace = trace;
            }

            /// <summary>Wake <see cref="Target"/> on the call at this tick (0: never).</summary>
            public long WakesOnTick;

            /// <summary>The device to wake at <see cref="WakesOnTick"/>.</summary>
            public Sleeper? Target;

            /// <summary>Devices to wake on every call.</summary>
            public Sleeper[]? WakeEvery;

            public void Clock(in SchedulerTick tick)
            {
                if (_trace != null) _trace.Add(_name, in tick);
                if (_calls != null) _calls.Add(Describe(_name, in tick));

                if (WakesOnTick != 0 && tick.CpuTick == WakesOnTick) Target?.WakeCall?.Invoke();
                if (WakeEvery != null)
                {
                    for (int i = 0; i < WakeEvery.Length; i++) WakeEvery[i].WakeCall?.Invoke();
                }
            }

            /// <summary>How a call is written in the list.</summary>
            protected virtual string Describe(string name, in SchedulerTick tick) => name + "@" + tick.CpuTick.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// A sleeping test device: answers <see cref="IWakeableDevice.ClocksUntilWork"/> from
        /// <see cref="Answers"/> in turn. A call is written "name@tickxclocks".
        /// </summary>
        internal sealed class Sleeper : Probe, IWakeableDevice
        {
            private int _answer;

            public Sleeper(string name, List<string> calls) : base(name, calls)
            {
            }

            public Sleeper(string name, Trace trace) : base(name, trace)
            {
            }

            /// <summary>The answers to <see cref="ClocksUntilWork"/>, in turn.</summary>
            public long[] Answers = new[] { 0L };

            /// <summary>The wake the scheduler gave.</summary>
            public DeviceWake? WakeCall;

            public void AttachWake(DeviceWake wake, double clockHz) => WakeCall = wake;

            public long ClocksUntilWork()
            {
                long answer = Answers[_answer];
                _answer = (_answer + 1) % Answers.Length;
                return answer;
            }

            protected override string Describe(string name, in SchedulerTick tick)
                => name + "@" + tick.CpuTick.ToString(CultureInfo.InvariantCulture) + "x" + tick.Clocks.ToString(CultureInfo.InvariantCulture);
        }
    }
}
