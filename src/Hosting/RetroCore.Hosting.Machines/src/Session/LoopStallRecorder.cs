//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Threading;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// Says which step of a loop a thread is stuck in, when one step takes too long.
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> Windows calls a window "Not responding" when its thread has read no window
    /// messages for 5 seconds, and shows that the moment the user clicks it. By then the thread has
    /// been stuck for a while and nothing says where. retrocore-cli's window did this at random
    /// times (Ronny, 2026-12-10), after three earlier causes had each been found only by taking a
    /// dump by hand. With this recorder the stuck step names itself in the log, every time.</para>
    /// <para><b>How.</b> The loop's thread calls <see cref="Enter"/> at the start of each step
    /// (two volatile writes and one clock read). A watcher thread looks every
    /// <see cref="WatchMilliseconds"/>: a step that has lasted <see cref="SlowMilliseconds"/> is
    /// reported once, again at <see cref="HungMilliseconds"/> (the point at which Windows calls the
    /// window "Not responding"), and once more when it ends, with how long it took. The reports go
    /// to the host's <see cref="StallReporter"/>, on the watcher thread while the step still runs
    /// and on the loop's thread when it has ended.</para>
    /// <para>It only reports. It changes nothing about the loop and rescues nothing: a stuck step
    /// is a defect to find and fix at its cause, and this gives the name of the step.</para>
    /// </remarks>
    public sealed class LoopStallRecorder
    {
        // ── Fields ──

        private readonly string[] _stepNames;
        private readonly StallReporter _report;
        private readonly TickSource _clock;
        private readonly long _ticksPerSecond;
        private Thread? _thread;
        private volatile bool _stop;
        private int _step = NoStep;
        private int _detail;
        private long _enteredTicks;
        private long _saidSlowFor;
        private long _saidHungFor;
        private long _lastLookTicks;
        private bool _looked;

        // ── Constants ──

        /// <summary>A step that has lasted this long is reported, in milliseconds.</summary>
        public const int SlowMilliseconds = 1000;

        /// <summary>
        /// A step that has lasted this long is reported again, in milliseconds: Windows calls a
        /// window "Not responding" when its thread has read no messages for this long.
        /// </summary>
        public const int HungMilliseconds = 5000;

        /// <summary>How often the watcher thread looks, in milliseconds.</summary>
        public const int WatchMilliseconds = 100;

        /// <summary>The step number while the loop is not inside any step (before it starts, after <see cref="Leave"/>).</summary>
        public const int NoStep = -1;

        // ── Delegates ──

        /// <summary>
        /// Takes one report line. Called on the watcher thread while a step still runs, and on the
        /// loop's thread when a slow step has ended; it must not wait for the loop's thread.
        /// </summary>
        /// <param name="message">
        /// The line, with the step's name and how long it has lasted.
        /// </param>
        public delegate void StallReporter(string message);

        /// <summary>
        /// Gives the time now, in ticks.
        /// </summary>
        /// <returns>
        /// The tick count.
        /// </returns>
        public delegate long TickSource();

        // ── Constructors ──

        /// <summary>
        /// Builds a recorder on the host's clock.
        /// </summary>
        /// <param name="stepNames">
        /// The steps' names in plain words, by step number.
        /// </param>
        /// <param name="report">
        /// Takes the report lines.
        /// </param>
        public LoopStallRecorder(string[] stepNames, StallReporter report)
            : this(stepNames, report, Stopwatch.GetTimestamp, Stopwatch.Frequency)
        {
        }

        /// <summary>
        /// Builds a recorder on a given clock (the tests give their own).
        /// </summary>
        /// <param name="stepNames">
        /// The steps' names in plain words, by step number.
        /// </param>
        /// <param name="report">
        /// Takes the report lines.
        /// </param>
        /// <param name="clock">
        /// Gives the time now, in ticks.
        /// </param>
        /// <param name="ticksPerSecond">
        /// How many of the clock's ticks make a second.
        /// </param>
        public LoopStallRecorder(string[] stepNames, StallReporter report, TickSource clock, long ticksPerSecond)
        {
            _stepNames = stepNames ?? throw new ArgumentNullException(nameof(stepNames));
            _report = report ?? throw new ArgumentNullException(nameof(report));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
            _ticksPerSecond = ticksPerSecond;
        }

        // ── Public methods ──

        /// <summary>
        /// Starts the watcher thread (a background thread: it never keeps the program alive).
        /// </summary>
        public void Start()
        {
            if (_thread != null) return;
            _stop = false;
            _thread = new Thread(WatchLoop)
            {
                IsBackground = true,
                Name = "loop stall recorder",
            };
            _thread.Start();
        }

        /// <summary>
        /// Stops the watcher thread.
        /// </summary>
        public void Stop()
        {
            _stop = true;
            _thread = null;
        }

        /// <summary>
        /// The loop's thread starts a step. When the step before it was slow, that is reported now,
        /// with how long it took.
        /// </summary>
        /// <param name="step">
        /// The step's number, an index into the names.
        /// </param>
        /// <param name="detail">
        /// A number that goes into the report with the step's name (the kind of window message
        /// being handled, say); 0 for none.
        /// </param>
        public void Enter(int step, int detail = 0)
        {
            long now = _clock();
            int before = _step;
            if (before != NoStep)
            {
                long lastedMs = (now - Volatile.Read(ref _enteredTicks)) * 1000 / _ticksPerSecond;
                if (lastedMs >= SlowMilliseconds)
                {
                    _report("The step '" + Name(before, _detail) + "' ended after " + lastedMs + " ms.");
                }
            }

            // The time first: the watcher may see the new time with the old step for a moment,
            // which reads as a step that has only just begun and is not reported.
            Volatile.Write(ref _enteredTicks, now);
            _detail = detail;
            Volatile.Write(ref _step, step);
        }

        /// <summary>
        /// The loop's thread is in no step now (it sleeps between two passes, or the loop has
        /// ended). A slow step before it is reported as by <see cref="Enter"/>.
        /// </summary>
        public void Leave()
        {
            Enter(NoStep);
        }

        /// <summary>
        /// One look by the watcher: reports the step the loop is in when it has lasted too long.
        /// The watcher thread calls this; a test calls it with its own clock.
        /// </summary>
        public void Check()
        {
            long now = _clock();

            // The watcher itself only sleeps WatchMilliseconds between two looks. When far more
            // time has gone by, this thread was held too, so the whole program stood still (a
            // garbage collection, a debugger or diagnostic tool that paused it, or a computer with
            // no memory or processor time to give) and the loop's thread is not the one to blame.
            if (_looked)
            {
                long sinceLastLookMs = (now - _lastLookTicks) * 1000 / _ticksPerSecond;
                if (sinceLastLookMs >= SlowMilliseconds)
                {
                    _report("The whole program stood still for " + sinceLastLookMs
                        + " ms: the recorder's own thread, which sleeps " + WatchMilliseconds + " ms at a time, was held as well.");
                }
            }
            _looked = true;
            _lastLookTicks = now;

            long entered = Volatile.Read(ref _enteredTicks);
            int step = Volatile.Read(ref _step);
            if (step == NoStep) return;
            long lastedMs = (now - entered) * 1000 / _ticksPerSecond;
            if (lastedMs >= HungMilliseconds && _saidHungFor != entered)
            {
                _saidHungFor = entered;
                _saidSlowFor = entered;
                _report("The step '" + Name(step, _detail) + "' has lasted " + lastedMs
                    + " ms and still runs. No window messages have been read for that long, so Windows now calls the window \"Not responding\".");
            }
            else if (lastedMs >= SlowMilliseconds && _saidSlowFor != entered)
            {
                _saidSlowFor = entered;
                _report("The step '" + Name(step, _detail) + "' has lasted " + lastedMs + " ms and still runs.");
            }
        }

        // ── Private methods ──

        private string Name(int step, int detail)
        {
            string name = step >= 0 && step < _stepNames.Length ? _stepNames[step] : "step " + step;
            return detail != 0 ? name + " (0x" + detail.ToString("X") + ")" : name;
        }

        private void WatchLoop()
        {
            while (!_stop)
            {
                Thread.Sleep(WatchMilliseconds);
                Check();
            }
        }
    }
}
