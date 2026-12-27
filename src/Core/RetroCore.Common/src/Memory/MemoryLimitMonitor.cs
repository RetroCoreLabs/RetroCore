//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Threading;

namespace RetroCore.Common.Memory
{
    /// <summary>
    /// Called when the memory in use reaches the warning level or the limit.
    /// </summary>
    /// <param name="usedBytes">
    /// The private bytes in use.
    /// </param>
    /// <param name="limitBytes">
    /// The limit in force.
    /// </param>
    public delegate void MemoryLevelReached(long usedBytes, long limitBytes);

    /// <summary>
    /// Says whether a machine is running now.
    /// </summary>
    /// <returns>
    /// True when the run loop runs a machine.
    /// </returns>
    public delegate bool MachineRunningProbe();

    /// <summary>
    /// The one memory check of the window app, retrocore-cli and the test runs: reads the private
    /// bytes of the process on a timer of its own and says when they reach the warning level and
    /// the limit. What happens then is up to whoever listens.
    /// </summary>
    /// <remarks>
    /// <para><b>The rule after a pause</b></para>
    /// When the limit is reached <see cref="OnLimitReached"/> is raised once. Nothing more is
    /// raised until the listener has answered with <see cref="LimitHandled"/>. If it paused a
    /// machine, the monitor then waits until that machine runs again (the user carried on). From
    /// that moment the next pause comes only when use has grown by another quarter of the limit
    /// (<see cref="GrowthPercent"/>; 1 GB with the 4 GB limit) over the use at the moment the user
    /// carried on, and never below the limit itself. If nothing was paused the same growth counts
    /// from now. When use falls below <see cref="RearmPercent"/> percent of the limit, everything
    /// starts over: a new warning at <see cref="WarningPercent"/> percent and a pause at the limit.
    ///
    /// <para><b>Memory nothing uses</b></para>
    /// A closed machine's memory stays in use until the runtime clears it away, and a machine can have
    /// 1 GB. So before anything is raised, what nothing holds is given back
    /// (<see cref="ProcessMemory.ReleaseUnused"/>) and the use is read again.
    ///
    /// <para><b>Cost</b></para>
    /// One read a second on a thread of its own, with no allocation in <see cref="Check"/>. The
    /// emulation loop is not touched. A thread and not the thread pool, so a test that keeps the
    /// pool busy cannot hold the check back.
    /// </remarks>
    public sealed class MemoryLimitMonitor : IDisposable
    {
        private readonly object _lock = new object();
        private readonly MemoryReading _reading;
        private readonly MemoryRelease _release;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private Thread? _thread;
        private long _limitBytes;
        private long _pauseAtBytes;
        private bool _warned;
        private State _state;

        /// <summary>The limit when no setting says otherwise: 4 GB, in megabytes.</summary>
        public const int DefaultLimitMegabytes = 4096;

        /// <summary>The largest limit the setting takes, in megabytes (1 TB).</summary>
        public const int MaxLimitMegabytes = 1024 * 1024;

        /// <summary>The warning level, in percent of the limit.</summary>
        public const int WarningPercent = 75;

        /// <summary>Below this, in percent of the limit, the warning and the pause are both new again.</summary>
        public const int RearmPercent = 70;

        /// <summary>How much use must grow after the user carried on before the next pause, in percent of the limit.</summary>
        public const int GrowthPercent = 25;

        /// <summary>The time between two checks, in milliseconds.</summary>
        public const int CheckIntervalMs = 1000;

        /// <summary>One megabyte in bytes.</summary>
        private const long Megabyte = 1024 * 1024;

        /// <summary>
        /// Raised once when use reaches <see cref="WarningPercent"/> percent of the limit, on the
        /// thread that checks.
        /// </summary>
        public event MemoryLevelReached? OnWarning;

        /// <summary>
        /// Raised when use reaches the limit, on the thread that checks. The listener answers with
        /// <see cref="LimitHandled"/>.
        /// </summary>
        public event MemoryLevelReached? OnLimitReached;

        /// <summary>
        /// Initializes a new instance of the <see cref="MemoryLimitMonitor"/> class with the
        /// default limit, not started.
        /// </summary>
        /// <param name="reading">
        /// How to read the memory in use; <see cref="ProcessMemory.ReadPrivateBytes"/> when null.
        /// </param>
        /// <param name="release">
        /// How to give back memory nothing uses; <see cref="ProcessMemory.ReleaseUnused"/> when null.
        /// </param>
        public MemoryLimitMonitor(MemoryReading? reading = null, MemoryRelease? release = null)
        {
            _release = release ?? ProcessMemory.ReleaseUnused;
            _reading = reading ?? ProcessMemory.ReadPrivateBytes;
            _limitBytes = DefaultLimitMegabytes * Megabyte;
            _pauseAtBytes = _limitBytes;
        }

        /// <summary>
        /// Gets or sets how the monitor learns that the user carried on after a pause.
        /// </summary>
        public MachineRunningProbe? IsMachineRunning { get; set; }

        /// <summary>
        /// Gets or sets the limit in megabytes (1 .. <see cref="MaxLimitMegabytes"/>). A new limit
        /// starts the warning and the pause over; a machine already paused stays paused until the
        /// user carries on.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is outside the range.</exception>
        public int LimitMegabytes
        {
            get
            {
                lock (_lock) { return (int)(_limitBytes / Megabyte); }
            }
            set
            {
                if (value < 1 || value > MaxLimitMegabytes) throw new ArgumentOutOfRangeException(nameof(value));
                lock (_lock)
                {
                    _limitBytes = value * Megabyte;
                    _pauseAtBytes = _limitBytes;
                    _warned = false;
                }
            }
        }

        /// <summary>
        /// Gets the memory in use now, in bytes; 0 when the system does not say.
        /// </summary>
        public long UsedBytes => _reading();

        /// <summary>
        /// Gets a value indicating whether a machine is paused by the limit, waiting for the user.
        /// </summary>
        public bool IsWaitingForUser
        {
            get
            {
                lock (_lock) { return _state == State.Paused; }
            }
        }

        /// <summary>
        /// Reads a limit as the settings and flags write it: a whole number of megabytes.
        /// </summary>
        /// <param name="text">The text, such as <c>8192</c>.</param>
        /// <param name="megabytes">Gets the limit in megabytes, or 0.</param>
        /// <returns>True when the text is a usable limit.</returns>
        public static bool TryParseLimit(string? text, out int megabytes)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out megabytes)
                && megabytes >= 1 && megabytes <= MaxLimitMegabytes)
            {
                return true;
            }

            megabytes = 0;
            return false;
        }

        /// <summary>
        /// Writes an amount of memory in whole megabytes, for messages.
        /// </summary>
        /// <param name="bytes">The amount in bytes.</param>
        /// <returns>For example <c>4096 MB</c>.</returns>
        public static string Describe(long bytes)
        {
            return (bytes / Megabyte).ToString(CultureInfo.InvariantCulture) + " MB";
        }

        /// <summary>
        /// Starts checking on a thread of its own. Does nothing when already started.
        /// </summary>
        public void Start()
        {
            lock (_lock)
            {
                if (_thread != null) return;
                _thread = new Thread(CheckLoop) { IsBackground = true, Name = "RetroCore-MemoryLimit" };
                _thread.Start();
            }
        }

        /// <summary>
        /// Stops checking.
        /// </summary>
        public void Dispose()
        {
            _stop.Set();
        }

        /// <summary>
        /// Does one check now. The timer thread calls it; tests call it directly.
        /// </summary>
        public void Check()
        {
            long used = _reading();
            if (used <= 0)
            {
                return;
            }

            if (IsAtALevel(used))
            {
                _release();
                used = _reading();
            }

            // Asked outside the lock: the probe belongs to the host.
            bool running = IsMachineRunning?.Invoke() ?? false;
            bool warn = false;
            bool reached = false;
            long limit;

            lock (_lock)
            {
                limit = _limitBytes;

                // The user carried on: the next pause counts from what is in use now, not from
                // what was in use when the machine was paused, so it can never come at once.
                if (_state == State.Paused && running)
                {
                    _state = State.Watching;
                    SetNextPause(used);
                }

                // Below the re-arm level everything starts over. Not at the warning level itself:
                // use that moves a little up and down there would warn again and again.
                if (used < limit / 100 * RearmPercent)
                {
                    _warned = false;
                    _pauseAtBytes = limit;
                }

                if (_state == State.Watching && used >= _pauseAtBytes)
                {
                    _state = State.Raised;
                    _warned = true;
                    reached = true;
                }
                else if (!_warned && used >= limit / 100 * WarningPercent)
                {
                    _warned = true;
                    warn = true;
                }
            }

            if (reached) OnLimitReached?.Invoke(used, limit);
            else if (warn) OnWarning?.Invoke(used, limit);
        }

        /// <summary>
        /// Tells the monitor what the listener did about <see cref="OnLimitReached"/>.
        /// </summary>
        /// <param name="paused">
        /// True when a running machine was paused; false when there was none to pause.
        /// </param>
        public void LimitHandled(bool paused)
        {
            long used = _reading();
            lock (_lock)
            {
                if (_state != State.Raised) return;
                if (paused)
                {
                    _state = State.Paused;
                }
                else
                {
                    _state = State.Watching;
                    SetNextPause(used);
                }
            }
        }

        /// <summary>Says whether this use would raise the warning or the limit.</summary>
        /// <param name="used">The bytes in use.</param>
        private bool IsAtALevel(long used)
        {
            lock (_lock)
            {
                return (_state == State.Watching && used >= _pauseAtBytes)
                    || (!_warned && used >= _limitBytes / 100 * WarningPercent);
            }
        }

        /// <summary>Sets the next pause a growth step above the use given, never below the limit.</summary>
        /// <param name="used">The bytes in use.</param>
        private void SetNextPause(long used)
        {
            long next = used + (_limitBytes / 100 * GrowthPercent);
            _pauseAtBytes = next > _limitBytes ? next : _limitBytes;
        }

        /// <summary>The thread that checks.</summary>
        private void CheckLoop()
        {
            while (!_stop.WaitOne(CheckIntervalMs))
            {
                try
                {
                    Check();
                }
                catch (Exception ex)
                {
                    // A listener that throws must not take the program down, and must be seen.
                    Logger.Log("[MemoryLimit] The memory check failed: " + ex, Logger.LogLevel.Error);
                }
            }
        }

        /// <summary>Where the monitor is.</summary>
        private enum State
        {
            /// <summary>Checking.</summary>
            Watching,

            /// <summary>The limit was raised; the listener has not answered.</summary>
            Raised,

            /// <summary>A machine is paused; waiting for the user to run it again.</summary>
            Paused,
        }
    }
}
