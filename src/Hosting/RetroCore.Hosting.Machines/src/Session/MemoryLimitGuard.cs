//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Common;
using RetroCore.Common.Memory;

namespace RetroCore.Hosting.Machines.Session
{
    /// <summary>
    /// Tells a host that the memory limit has something to say or do.
    /// </summary>
    /// <remarks>Raised on the memory check's own thread; the host calls <see cref="MemoryLimitGuard.DeliverIfDue"/>.</remarks>
    public delegate void MemoryLimitDue();

    /// <summary>
    /// Pauses the running machine and shows why.
    /// </summary>
    /// <param name="title">The headline.</param>
    /// <param name="lines">What happened and what the user can do.</param>
    public delegate void MemoryLimitPause(string title, IReadOnlyList<string> lines);

    /// <summary>
    /// What the window app and retrocore-cli do at the memory limit, shared by both: a warning at
    /// 75 percent, and at the limit the running machine is paused with a plain message. Nothing is
    /// lost: the user runs the machine on (Continue, <c>machine.run</c>) or saves and closes.
    /// </summary>
    /// <remarks>
    /// Made by <c>CliIntegrationBootstrap</c> and put in the host's services; a host turns the
    /// check on with <see cref="Start"/>, so test hosts stay without it. The check runs on its own
    /// thread and only records what is due; <see cref="DeliverIfDue"/> carries it out on the
    /// thread the host chooses (retrocore-cli: the loop that runs the machine). When the machine is
    /// paused again after the user carried on: see <see cref="MemoryLimitMonitor"/>.
    /// </remarks>
    public sealed class MemoryLimitGuard
    {
        private readonly object _lock = new object();
        private readonly MemoryLimitMonitor _monitor;
        private readonly IMachineRunControl? _run;
        private readonly IMachineSession _session;
        private readonly ICommandOutputSink _output;
        private bool _warningDue;
        private bool _limitDue;
        private long _usedBytes;
        private long _limitBytes;

        /// <summary>
        /// The headline of the pause.
        /// </summary>
        public const string PauseTitle = "Machine paused: RetroCore has reached its memory limit";

        /// <summary>
        /// Raised when <see cref="DeliverIfDue"/> has something to do.
        /// </summary>
        public event MemoryLimitDue? OnDue;

        /// <summary>
        /// Initializes a new instance of the <see cref="MemoryLimitGuard"/> class, not started.
        /// </summary>
        /// <param name="monitor">The shared memory check.</param>
        /// <param name="session">The session that holds the machine.</param>
        /// <param name="run">The host's run and pause switch, or null when the host has none.</param>
        /// <param name="output">Where the messages go; a host shows errors in its window.</param>
        /// <exception cref="ArgumentNullException">Thrown when a needed argument is null.</exception>
        public MemoryLimitGuard(MemoryLimitMonitor monitor, IMachineSession session, IMachineRunControl? run, ICommandOutputSink output)
        {
            _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _run = run;
            _monitor.IsMachineRunning = IsMachineRunning;
            _monitor.OnWarning += OnWarning;
            _monitor.OnLimitReached += OnLimitReached;
        }

        /// <summary>
        /// Gets the check itself, for its limit and its readings.
        /// </summary>
        public MemoryLimitMonitor Monitor => _monitor;

        /// <summary>
        /// Gets or sets how the host pauses its machine and shows the message on the screen; null
        /// only switches the run loop off (<c>machine.pause</c>).
        /// </summary>
        public MemoryLimitPause? Pause { get; set; }

        /// <summary>
        /// Gets the message to keep on the screen while the machine is paused by the limit, or an
        /// empty string.
        /// </summary>
        public string PausedMessage => _monitor.IsWaitingForUser && !IsMachineRunning() ? PauseTitle : string.Empty;

        /// <summary>
        /// Turns the check on.
        /// </summary>
        public void Start()
        {
            _monitor.Start();
        }

        /// <summary>
        /// Gives the warning or pauses the machine when one is due. Call on the host's thread.
        /// </summary>
        /// <returns>The message shown, or null when nothing was due.</returns>
        public string? DeliverIfDue()
        {
            bool warn;
            bool limit;
            long used;
            long limitBytes;
            lock (_lock)
            {
                if (!_warningDue && !_limitDue) return null;
                warn = _warningDue;
                limit = _limitDue;
                used = _usedBytes;
                limitBytes = _limitBytes;
                _warningDue = false;
                _limitDue = false;
            }

            string usedText = MemoryLimitMonitor.Describe(used);
            string limitText = MemoryLimitMonitor.Describe(limitBytes);
            string message;
            if (limit)
            {
                bool running = IsMachineRunning();
                if (running) PauseMachine(usedText, limitText);

                // After the pause, so the check cannot take the machine still running for the user carrying on.
                _monitor.LimitHandled(running);
                message = running
                    ? PauseTitle + ": " + usedText + " in use, the limit is " + limitText + ". Nothing is lost; run it on ('machine.run') or save and close."
                    : "RetroCore has reached its memory limit: " + usedText + " in use, the limit is " + limitText + ". No machine is running, so none was paused.";
            }
            else if (warn)
            {
                message = "RetroCore uses " + usedText + " of memory, "
                    + MemoryLimitMonitor.WarningPercent + " % of its limit of " + limitText + ". At the limit the running machine is paused.";
            }
            else
            {
                return null;
            }

            Logger.Log("[MemoryLimit] " + message, limit ? Logger.LogLevel.Error : Logger.LogLevel.Warning);
            _output.WriteError(message);
            return message;
        }

        // Pauses through the host's own way, else the run loop's switch.
        private void PauseMachine(string usedText, string limitText)
        {
            if (Pause == null)
            {
                _run!.SetAutoRun(false);
                return;
            }

            List<string> lines = new List<string>
            {
                "In use: " + usedText + ". Limit: " + limitText + ".",
                string.Empty,
                "The machine is paused so the computer does not run out of memory.",
                "Nothing is lost.",
                string.Empty,
                "Press Continue (toolbar or Machine menu) to carry on: the machine is",
                "paused again only if the program grows by another "
                    + MemoryLimitMonitor.GrowthPercent + " % of the limit.",
                "Or save your work and close the program.",
                string.Empty,
                "The console command 'memory.limit <megabytes>' sets another limit.",
            };
            Pause(PauseTitle, lines);
        }

        private bool IsMachineRunning()
        {
            return _run != null && _session.IsAttached && _run.IsAutoRunning;
        }

        // On the check's thread: note it and tell the host.
        private void OnWarning(long usedBytes, long limitBytes)
        {
            lock (_lock)
            {
                _warningDue = true;
                _usedBytes = usedBytes;
                _limitBytes = limitBytes;
            }
            OnDue?.Invoke();
        }

        private void OnLimitReached(long usedBytes, long limitBytes)
        {
            lock (_lock)
            {
                _limitDue = true;
                _usedBytes = usedBytes;
                _limitBytes = limitBytes;
            }
            OnDue?.Invoke();
        }
    }
}
