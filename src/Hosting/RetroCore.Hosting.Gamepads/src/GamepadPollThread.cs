//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Controllers;

namespace RetroCore.Hosting.Gamepads
{
    /// <summary>
    /// Runs an <see cref="SdlGamepadReader"/> on a background thread, for a front end whose own
    /// thread must not wait on SDL (the window program).
    /// </summary>
    /// <remarks>
    /// <para>Every SDL call (start, poll, stop) happens on this one thread. The thread only writes
    /// the <see cref="GamepadInbox"/>, which takes a lock; the machine's thread reads the inbox
    /// once per frame through the controller router. The window's input queue is NOT written from
    /// here: its one writer stays the window's own thread.</para>
    /// <para>The pads are read every <see cref="PollIntervalMs"/> milliseconds, our own choice:
    /// often enough that a press is seen within a frame of a 60 Hz machine.</para>
    /// </remarks>
    public sealed class GamepadPollThread : IDisposable
    {
        // ── Fields ──

        private readonly GamepadInbox _inbox;
        private readonly object _gate = new object();
        private Thread? _thread;
        private volatile bool _stop;

        // ── Constants ──

        /// <summary>
        /// The time between two polls, in milliseconds.
        /// </summary>
        public const int PollIntervalMs = 8;

        // ── Events ──

        /// <summary>
        /// Raised on the poll thread with the reader's messages.
        /// </summary>
        public event GamepadReaderLogHandler? Log;

        // ── Constructors ──

        /// <summary>
        /// Builds a poll thread for an inbox; nothing runs until <see cref="Start"/>.
        /// </summary>
        /// <param name="inbox">
        /// The inbox the pads are published into.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="inbox"/> is null.
        /// </exception>
        public GamepadPollThread(GamepadInbox inbox)
        {
            _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        }

        // ── Properties ──

        /// <summary>
        /// Gets a value indicating whether the thread is running.
        /// </summary>
        public bool IsRunning
        {
            get
            {
                lock (_gate)
                {
                    return _thread != null;
                }
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Starts the thread; a second call does nothing.
        /// </summary>
        public void Start()
        {
            lock (_gate)
            {
                if (_thread != null)
                {
                    return;
                }
                _stop = false;
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "RetroCore game pads",
                };
                _thread.Start();
            }
        }

        /// <summary>
        /// Stops the thread and waits for it; the reader closes every pad on the way out.
        /// </summary>
        public void Stop()
        {
            Thread? thread;
            lock (_gate)
            {
                thread = _thread;
                _thread = null;
            }
            if (thread == null)
            {
                return;
            }
            _stop = true;
            thread.Join();
        }

        /// <summary>
        /// Stops the thread (<see cref="Stop"/>).
        /// </summary>
        public void Dispose()
        {
            Stop();
        }

        // ── Private methods ──

        // The thread: start SDL, poll until told to stop, stop SDL.
        private void Run()
        {
            using SdlGamepadReader reader = new SdlGamepadReader(_inbox);
            reader.Log += OnReaderLog;
            if (!reader.Start(out _))
            {
                // The reader said why through Log; the thread ends and no pad works.
                return;
            }
            while (!_stop)
            {
                reader.Poll();
                Thread.Sleep(PollIntervalMs);
            }
        }

        // Passes the reader's message on.
        private void OnReaderLog(string message)
        {
            Log?.Invoke(message);
        }
    }
}
