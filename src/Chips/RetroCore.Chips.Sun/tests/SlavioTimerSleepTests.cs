//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The counter/timers count many steps in one call exactly as one step per call, and
    /// sleep between limit matches without moving a single interrupt edge.
    /// </summary>
    /// <remarks>
    /// The scheduler here is the one of an 85 MHz SPARCstation 5: the chip is clocked at
    /// <see cref="SlavioTimer.CountRateHz"/>, 42.5 CPU ticks a clock, so its calls land on
    /// whole ticks 42 or 43 apart, and the scheduler counts 11 ns a tick.
    /// </remarks>
    [TestFixture]
    public class SlavioTimerSleepTests
    {
        private const double CpuHz = 85_000_000;
        private const long NanosecondsPerTick = 11;

        // Register offsets of one channel's window.
        private const uint OffLimit = 0x0;
        private const uint OffCounter = 0x4;
        private const uint OffStartStop = 0xC;
        private const uint OffConfiguration = 0x10;

        // The clock the script has reached, the last clock the chip was called on, and the log.
        private long _clock;
        private long _calledClock;
        private bool _sleeping;
        private SlavioTimer? _timer;
        private List<string> _log = new();

        // What a scripted step does to the chip.
        private delegate void ScriptAction(SlavioTimer timer);

        [Test]
        public void ManyStepsInOneCall_CountAsOneStepPerCall()
        {
            // A limit matched many times, and a free-running channel that runs over the top
            // of its 22 bits (0x400000 steps) and starts over.
            SlavioTimer single = NewTimerWithLimits();
            SlavioTimer bulk = NewTimerWithLimits();
            int singleRises = 0;
            int bulkRises = 0;
            single.OnSystemTimerIrq += a => { if (a) singleRises++; };
            bulk.OnSystemTimerIrq += a => { if (a) bulkRises++; };

            const int Steps = 4_500_000;
            for (int i = 0; i < Steps; i++)
            {
                single.Tick(500);
            }
            bulk.Tick(Steps / 2 * 500);
            bulk.Tick(Steps / 2 * 500);

            Assert.That(bulk.System.Count, Is.EqualTo(single.System.Count));
            Assert.That(bulk.System.Reached, Is.EqualTo(single.System.Reached));
            Assert.That(bulk.Cpu0.Count, Is.EqualTo(single.Cpu0.Count));
            Assert.That(bulk.Cpu0.Reached, Is.EqualTo(single.Cpu0.Reached));
            Assert.That(bulkRises, Is.EqualTo(singleRises));
        }

        [Test]
        public void UserTimer_ManyStepsInOneCall_CountAsOneStepPerCall()
        {
            SlavioTimer single = new SlavioTimer();
            SlavioTimer bulk = new SlavioTimer();
            for (int k = 0; k < 2; k++)
            {
                SlavioTimer t = k == 0 ? single : bulk;
                t.WriteChannelRegister(0, OffConfiguration, 1);
                t.WriteChannelRegister(1, OffStartStop, 1);
                // Close to the top of the 54 bits, so the run carries into the MSW and rolls over.
                t.WriteChannelRegister(1, OffLimit, 0x7FFFFFFF);
                t.WriteChannelRegister(1, OffCounter, 0xFFF0_0000);
            }

            const int Steps = 3_000_000;
            for (int i = 0; i < Steps; i++)
            {
                single.Tick(500);
            }
            bulk.Tick(Steps * 500);

            Assert.That(single.Cpu0.Reached, Is.EqualTo(SlavioTimer.TimerReached), "the run must roll over");
            // Worked out by hand: the start is 2048 steps below the 54-bit top (0xFFF00000 has
            // 0x100000 = 2048 x 0x200 to go to the carry, and the MSW is all ones), the step
            // past the top lands on 0, and the rest count on from there.
            const long Left = Steps - 2048;
            Assert.That(single.Cpu0.CountHigh, Is.EqualTo((uint)(Left >> 23)));
            Assert.That(single.Cpu0.Count, Is.EqualTo((uint)(Left << 9)));
            Assert.That(bulk.Cpu0.Count, Is.EqualTo(single.Cpu0.Count));
            Assert.That(bulk.Cpu0.CountHigh, Is.EqualTo(single.Cpu0.CountHigh));
            Assert.That(bulk.Cpu0.Reached, Is.EqualTo(single.Cpu0.Reached));
        }

        [Test]
        public void NoLimit_HasNoWork()
        {
            SlavioTimer timer = new SlavioTimer();
            timer.AttachWake(NoWake, SlavioTimer.CountRateHz);
            timer.Clock(new SchedulerTick(0, 0, 1));

            Assert.That(timer.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        // Limits set, matched, cleared by limit reads, a counter read, the switch to the user
        // timer: every interrupt edge and every read must come on the same clock with the same
        // value, sleeping or not.
        [Test]
        public void Sleeping_DoesExactlyWhatClockByClockDoes()
        {
            List<string> reference = RunScript(sleeping: false, out int referenceCalls);
            List<string> sleeping = RunScript(sleeping: true, out int sleepingCalls);

            Assert.That(reference.Count, Is.GreaterThan(20), "the script must keep the timer busy");
            Assert.That(sleeping, Is.EqualTo(reference));
            Assert.That(sleepingCalls, Is.LessThan(referenceCalls / 50), "the timer sleeps between matches");
        }

        private List<string> RunScript(bool sleeping, out int calls)
        {
            _clock = 0;
            _calledClock = -1;
            _sleeping = sleeping;
            _log = new List<string>();
            SlavioTimer timer = new SlavioTimer();
            _timer = timer;
            timer.AttachWake(CatchUp, SlavioTimer.CountRateHz);
            timer.OnSystemTimerIrq += a => _log.Add($"system {(a ? "on" : "off")} at {_clock}");
            timer.OnCpuTimerIrq += a => _log.Add($"cpu {(a ? "on" : "off")} at {_clock}");
            Call(timer);

            long[] at = { 100, 9_000, 9_500, 21_000, 21_001, 33_333, 47_000, 52_000, 60_000, 70_000, 71_000 };
            ScriptAction[] actions =
            {
                t => { t.WriteChannelRegister(0, OffLimit, 4000u << 9); t.WriteChannelRegister(1, OffLimit, 1234u << 9); },
                t => _log.Add($"read system limit {t.ReadChannelRegister(0, OffLimit):X8} at {_clock}"),
                t => _log.Add($"read cpu limit {t.ReadChannelRegister(1, OffLimit):X8} at {_clock}"),
                t => _log.Add($"read system counter {t.ReadChannelRegister(0, OffCounter):X8} at {_clock}"),
                t => _log.Add($"read system limit {t.ReadChannelRegister(0, OffLimit):X8} at {_clock}"),
                t => _log.Add($"read cpu limit {t.ReadChannelRegister(1, OffLimit):X8} at {_clock}"),
                t => t.WriteChannelRegister(1, 0x8, 777u << 9),
                t => _log.Add($"read cpu limit {t.ReadChannelRegister(1, OffLimit):X8} at {_clock}"),
                t => { t.WriteChannelRegister(0, OffConfiguration, 1); t.WriteChannelRegister(1, OffStartStop, 1); },
                t => _log.Add($"read user timer {t.ReadChannelRegister(1, OffLimit):X8} {t.ReadChannelRegister(1, OffCounter):X8} at {_clock}"),
                t => _log.Add($"read system limit {t.ReadChannelRegister(0, OffLimit):X8} at {_clock}"),
            };

            calls = 1;
            for (int i = 0; i < at.Length; i++)
            {
                calls += RunTo(timer, at[i]);
                actions[i](timer);
            }
            calls += RunTo(timer, 90_000);
            _log.Add($"end system {timer.System.Count:X8} {timer.System.Reached:X8} cpu {timer.Cpu0.Count:X8} {timer.Cpu0.CountHigh:X8}");
            return _log;
        }

        // Runs to a clock: a call per clock, or calls as far apart as the timer says, the last
        // one cut short at the target the way a wake cuts a sleep.
        private int RunTo(SlavioTimer timer, long target)
        {
            int calls = 0;
            while (_clock < target)
            {
                long run = 1;
                if (_sleeping)
                {
                    long idle = timer.ClocksUntilWork();
                    run = idle >= target - _clock ? target - _clock : idle + 1;
                }
                _clock += run;
                Call(timer);
                calls++;
            }
            return calls;
        }

        // The timer's wake: a sleeping timer is first called on the clock the script is at.
        private void CatchUp()
        {
            if (_sleeping && _timer != null && _calledClock < _clock)
            {
                Call(_timer);
            }
        }

        private void Call(SlavioTimer timer)
        {
            _calledClock = _clock;
            timer.Clock(new SchedulerTick(TickOf(_clock) * NanosecondsPerTick, TickOf(_clock), 1));
        }

        // The CPU tick a clock lands on: the next whole tick at or after 42.5 ticks a clock.
        private static long TickOf(long clock)
        {
            return (long)System.Math.Ceiling(clock * CpuHz / SlavioTimer.CountRateHz);
        }

        private static void NoWake()
        {
        }

        private static SlavioTimer NewTimerWithLimits()
        {
            SlavioTimer t = new SlavioTimer();
            t.WriteChannelRegister(0, OffLimit, 0);            // system free-runs over the top
            t.WriteChannelRegister(1, OffLimit, 70_001u << 9); // cpu counter matches every 70000 steps
            return t;
        }
    }
}
