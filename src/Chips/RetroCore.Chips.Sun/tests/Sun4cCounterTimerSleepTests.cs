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
    /// The Sun-4c counter/timers sleep between limit matches without moving an interrupt edge or
    /// changing a value the CPU reads.
    /// </summary>
    /// <remarks>
    /// The clock is the SPARCstation 2's: the chip is on the 40 MHz CPU clock, 25 ns apart, and
    /// 40 clocks make one count.
    /// </remarks>
    [TestFixture]
    public class Sun4cCounterTimerSleepTests
    {
        private const double ClockHz = 40_000_000;
        private const long NanosecondsPerClock = 25;

        private const uint Base = Sun4cCounterTimer.DefaultBase;
        private const uint Counter0 = Base + 0x0;
        private const uint Limit0 = Base + 0x4;
        private const uint Counter1 = Base + 0x8;
        private const uint Limit1 = Base + 0xC;

        // The clock the script has reached, the last clock the chip was called on, and the log.
        private long _clock;
        private long _calledClock;
        private long _nextClock;
        private int _calls;
        private Sun4cCounterTimer? _timer;
        private List<string> _log = new();

        // What a scripted step does to the chip.
        private delegate void ScriptAction(Sun4cCounterTimer timer);

        /// <summary>
        /// Limits set and matched, acknowledged by whole-word reads, not by part reads, a test
        /// write of a counter, a limit written while the chip sleeps, a free run over the top.
        /// </summary>
        [Test]
        public void Sleeping_DoesExactlyWhatClockByClockDoes()
        {
            List<string> reference = RunScript(sleeping: false, out int referenceCalls);
            List<string> sleeping = RunScript(sleeping: true, out int sleepingCalls);

            Assert.That(reference.Count, Is.GreaterThan(20), "the script must keep the timers busy");
            Assert.That(sleeping, Is.EqualTo(reference));
            Assert.That(sleepingCalls, Is.LessThan(referenceCalls / 50), "the chip sleeps between matches");
        }

        /// <summary>
        /// Bytes read by two instructions are two reads: the chip is clocked in between, so the
        /// second does not go on with the word the first one took.
        /// </summary>
        [Test]
        public void ReadBrokenOffByAnotherInstruction_ClearsNothing()
        {
            Start(sleeping: true);
            WriteWord(_timer!, Limit0, 10);
            RunTo(20 * 40, sleeping: true);
            Assert.That(_timer!.Level10Asserted, Is.True);

            _timer.ReadByte(Limit0);
            RunTo(_clock + 1, sleeping: true);
            _timer.ReadByte(Limit0 + 1);
            _timer.ReadByte(Limit0 + 2);
            _timer.ReadByte(Limit0 + 3);

            Assert.That(_timer.Level10Asserted, Is.True, "no whole-word read was made");
        }

        private List<string> RunScript(bool sleeping, out int calls)
        {
            Start(sleeping);
            long[] at = { 100, 9_001, 9_500, 21_000, 21_001, 47_017, 52_000, 90_000, 130_000, 200_000, 260_000 };
            ScriptAction[] actions =
            {
                t => { WriteWord(t, Limit0, 100); WriteWord(t, Limit1, 77); },
                t => LogRead(t, "limit 0", Limit0),
                t => LogRead(t, "counter 1", Counter1),
                t => LogRead(t, "limit 1", Limit1),
                t => LogRead(t, "counter 0", Counter0),
                t => { t.WriteByte(Counter0 + 2, 0x04); LogRead(t, "counter 0", Counter0); },
                t => LogRead(t, "limit 0", Limit0),
                t => WriteWord(t, Limit1, 300),
                t => { LogRead(t, "limit 1", Limit1); LogRead(t, "limit 0", Limit0); },
                t => { WriteWord(t, Limit0, 0); WriteWord(t, Counter0, 0x1F_FF00); },
                t => { LogRead(t, "counter 0", Counter0); LogRead(t, "limit 0", Limit0); },
            };
            for (int i = 0; i < at.Length; i++)
            {
                RunTo(at[i], sleeping);
                actions[i](_timer!);
            }
            RunTo(300_000, sleeping);
            LogRead(_timer!, "counter 0", Counter0);
            LogRead(_timer!, "counter 1", Counter1);
            calls = _calls;
            return _log;
        }

        private void Start(bool sleeping)
        {
            _clock = 0;
            _calledClock = -1;
            _nextClock = 0;
            _calls = 0;
            _log = new List<string>();
            _timer = new Sun4cCounterTimer();
            if (sleeping) _timer.AttachWake(Wake, ClockHz);
            _timer.OnLevel10Changed += a => _log.Add($"level 10 {(a ? "on" : "off")} at {_clock}");
            _timer.OnLevel14Changed += a => _log.Add($"level 14 {(a ? "on" : "off")} at {_clock}");
            Call();
        }

        // Runs the clocks after the present one, up to and with the last one given.
        private void RunTo(long lastClock, bool sleeping)
        {
            while (_clock < lastClock)
            {
                _clock++;
                if (_clock < _nextClock) continue;
                Call();
                long skip = sleeping ? _timer!.ClocksUntilWork() : 0;
                _nextClock = skip == IWakeableDevice.NoWorkUntilWoken ? long.MaxValue : _clock + skip + 1;
            }
        }

        // The scheduler's answer to a wake: one call for the clocks slept through, then awake.
        private void Wake()
        {
            if (_calledClock != _clock) Call();
            _nextClock = _clock + 1;
        }

        private void Call()
        {
            long clocks = _clock - _calledClock;
            _calledClock = _clock;
            _calls++;
            _timer!.Clock(new SchedulerTick(_clock * NanosecondsPerClock, _clock, clocks));
        }

        private void LogRead(Sun4cCounterTimer t, string name, uint address)
        {
            uint word = 0;
            for (uint i = 0; i < 4; i++) word = (word << 8) | t.ReadByte(address + i);
            _log.Add($"read {name} {word:X8} at {_clock}");
        }

        private static void WriteWord(Sun4cCounterTimer t, uint address, uint microseconds)
        {
            uint value = microseconds << Sun4cCounterTimer.CountShift;
            for (int i = 0; i < 4; i++) t.WriteByte(address + (uint)i, (byte)(value >> (24 - (i * 8))));
        }
    }
}
