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

namespace RetroCore.Machines.Base.Scheduler.Tests
{
    /// <summary>
    /// Devices on one clock fire as a group. Nothing but the speed may show it, so each script here runs
    /// twice: with plain devices, which are grouped, and with the same devices as sleeping devices that
    /// never sleep, which are scheduled one by one. Both must give the same calls in the same order.
    /// </summary>
    [TestFixture]
    public class DeviceSchedulerGroupTests
    {
        private const double OneMhz = 1_000_000;
        private const int DeviceCount = 9;
        private const int SleepingDevices = 3;

        // Few rates, so that many devices share one; two of them are not whole numbers of ticks.
        private static readonly double[] s_intervals = { 1, 2, 2, 2, 5, 10, 2.5, 1.0 + (1.0 / 3.0) };

        private enum Action
        {
            None,
            Wake,
            Register,
            Unregister,
            ChangeClock,
            Reset,
            Throw
        }

        [Test]
        public void RandomScripts_GiveTheSameCallsWithAndWithoutGroups([Range(0, 7)] int part)
        {
            for (int i = 0; i < 100; i++)
            {
                int seed = (part * 100) + i;
                List<string> alone = new Script(seed, grouped: false).Run();
                List<string> grouped = new Script(seed, grouped: true).Run();
                int count = Math.Min(alone.Count, grouped.Count);
                for (int j = 0; j < count; j++)
                {
                    if (alone[j] != grouped[j]) Assert.Fail($"seed {seed}, call {j}: alone {alone[j]}, grouped {grouped[j]}");
                }
                Assert.That(grouped, Has.Count.EqualTo(alone.Count), $"seed {seed}");
                Assert.That(count, Is.GreaterThan(500), $"seed {seed}");
            }
        }

        /// <summary>
        /// One random run: what happens between the steps, and what devices do from inside their clock.
        /// </summary>
        private sealed class Script
        {
            private readonly bool _grouped;
            private readonly Random _random;
            private readonly DeviceScheduler _scheduler = new DeviceScheduler(OneMhz);
            private readonly List<string> _calls = new List<string>();
            private readonly Plain[] _devices = new Plain[DeviceCount];
            private readonly double[] _rates = new double[DeviceCount];

            public Script(int seed, bool grouped)
            {
                _grouped = grouped;
                _random = new Random(seed);
            }

            public List<string> Run()
            {
                for (int i = 0; i < DeviceCount; i++)
                {
                    // The last ones sleep for real in both runs.
                    bool sleeps = i >= DeviceCount - SleepingDevices;
                    _devices[i] = sleeps ? new Sleeping(this, i, 4) : _grouped ? new Plain(this, i) : new Sleeping(this, i, 0);
                    _rates[i] = OneMhz / s_intervals[_random.Next(s_intervals.Length)];
                }
                // In mixed order, so that sleeping devices also stand between the members of a group.
                int first = _random.Next(DeviceCount);
                for (int i = 0; i < DeviceCount; i++) Register((first + (i * 4)) % DeviceCount);

                for (int step = 0; step < 300; step++)
                {
                    int before = _calls.Count;
                    try
                    {
                        if (_random.Next(3) == 0) _scheduler.ProcessTick();
                        else _scheduler.ProcessTicks(_random.Next(1, 24));
                        if (_random.Next(12) == 0) Do((Action)_random.Next(1, 6), _random.Next(DeviceCount));
                    }
                    catch (InvalidOperationException)
                    {
                        _calls.Add("thrown");
                    }
                    if (_calls.Count == before) _calls.Add("quiet@" + _scheduler.CurrentTick);
                    _calls.Add("due " + Math.Max(_scheduler.NextDueTick, _scheduler.CurrentTick));
                }
                return _calls;
            }

            /// <summary>
            /// A device was called.
            /// </summary>
            public void Called(int index, in SchedulerTick tick)
            {
                _calls.Add(index + "@" + tick.CpuTick + "x" + tick.Clocks + "/" + tick.EmulatedNanoseconds);
                int chance = _random.Next(400);
                if (chance < 20) Do(Action.Wake, _random.Next(DeviceCount));
                else if (chance < 26) Do((Action)_random.Next(1, 7), _random.Next(DeviceCount));
            }

            private void Do(Action action, int index)
            {
                _calls.Add(action + " " + index);
                switch (action)
                {
                    // Only those that sleep in both runs: a wake makes the scheduler look at its queues.
                    case Action.Wake:
                        if (index >= DeviceCount - SleepingDevices) ((Sleeping)_devices[index]).WakeCall?.Invoke();
                        break;
                    case Action.Register:
                        _rates[index] = OneMhz / s_intervals[_random.Next(s_intervals.Length)];
                        Register(index);
                        break;
                    case Action.Unregister: _scheduler.UnregisterDevice(_devices[index]); break;
                    case Action.ChangeClock: _scheduler.UpdateCpuClockSpeed(OneMhz * (1 + (0.5 * _random.Next(3)))); break;
                    case Action.Reset: _scheduler.ResetScheduling(); break;
                    case Action.Throw: throw new InvalidOperationException("a device that fails");
                }
            }

            private void Register(int index) => _scheduler.RegisterDeviceByFrequency(_devices[index], _rates[index], "d" + index);
        }

        private class Plain : ISchedulableDevice
        {
            private readonly Script _script;
            private readonly int _index;

            public Plain(Script script, int index)
            {
                _script = script;
                _index = index;
            }

            public void Clock(in SchedulerTick tick) => _script.Called(_index, in tick);
        }

        private sealed class Sleeping : Plain, IWakeableDevice
        {
            private readonly int _longest;
            private int _answer;

            public Sleeping(Script script, int index, int longest) : base(script, index)
            {
                _longest = longest;
            }

            public DeviceWake? WakeCall { get; private set; }

            public void AttachWake(DeviceWake wake, double clockHz) => WakeCall = wake;

            // 0 for ever, or 0, 1, 2 ... in turn with a sleep until woken at the end.
            public long ClocksUntilWork()
            {
                if (_longest == 0) return 0;
                _answer = (_answer + 1) % (_longest + 1);
                return _answer == _longest ? IWakeableDevice.NoWorkUntilWoken : _answer;
            }
        }
    }
}
