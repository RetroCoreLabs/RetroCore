//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// A clock for engine tests whose time moves only when the engine waits, so a busy computer cannot
// change the result. A test project takes it in with a Compile line in its project file.

#nullable enable

using System;
using System.Threading;
using RetroCore.Hosting;

namespace RetroCore.Testing
{
    /// <summary>
    /// Time that passes while the engine waits, and in it a sound device or a screen that comes by at
    /// even intervals.
    /// </summary>
    /// <remarks>
    /// Running the machine takes no time here: it stands for a computer that is fast enough. Not for
    /// full speed, where the engine waits for nothing and so no time would pass.
    /// </remarks>
    internal sealed class SimulatedClock : HostClock
    {
        /// <summary>What a turn given to other threads takes, in milliseconds.</summary>
        private const double YieldMs = 0.01;

        private readonly double _periodMs;
        private readonly double _endMs;
        private readonly TimedCall _call;
        private readonly ManualResetEventSlim _ended = new ManualResetEventSlim(false);
        private double _nowMs;
        private double _nextMs;

        /// <summary>Something that happens at a moment.</summary>
        /// <param name="nowMs">The moment, in milliseconds since the start.</param>
        public delegate void TimedCall(double nowMs);

        /// <summary>Creates the clock at zero.</summary>
        /// <param name="periodMs">The time between two calls, in milliseconds.</param>
        /// <param name="endMs">When the time stops, in milliseconds.</param>
        /// <param name="call">What is called, on the engine's thread, while the engine waits.</param>
        public SimulatedClock(double periodMs, double endMs, TimedCall call)
        {
            _periodMs = periodMs;
            _endMs = endMs;
            _call = call;
        }

        /// <inheritdoc/>
        public override double NowMs => Volatile.Read(ref _nowMs);

        /// <inheritdoc/>
        public override void Sleep(int milliseconds)
        {
            SleptMs += milliseconds;
            Pass(milliseconds);
        }

        /// <summary>How long the engine has slept, in milliseconds of the simulated time.</summary>
        public double SleptMs { get; private set; }

        /// <inheritdoc/>
        public override void Yield() => Pass(YieldMs);

        /// <summary>Waits, in real time, until the simulated time is over.</summary>
        /// <param name="limitMs">The longest wait, in milliseconds of real time.</param>
        /// <returns>Whether the end was reached.</returns>
        public bool WaitForEnd(int limitMs) => _ended.Wait(limitMs);

        /// <summary>Lets time pass and makes the calls that are due in it, each at its own moment.</summary>
        /// <param name="milliseconds">How long.</param>
        private void Pass(double milliseconds)
        {
            if (_ended.IsSet)
            {
                // Over: the engine still turns until the test stops it.
                Thread.Sleep(1);
                return;
            }

            double until = _nowMs + milliseconds;
            while (_nextMs <= until && _nextMs < _endMs)
            {
                Volatile.Write(ref _nowMs, _nextMs);
                _call(_nextMs);
                _nextMs += _periodMs;
            }

            Volatile.Write(ref _nowMs, until);
            if (until >= _endMs) _ended.Set();
        }
    }
}
