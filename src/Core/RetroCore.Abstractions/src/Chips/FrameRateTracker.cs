//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Reusable frame-rate / frame-count tracker for any
    /// <see cref="IDisplayChip"/>. Composed by <c>DisplayChipBase</c> and by
    /// standalone display chips that don't inherit the base class. Tracks
    /// <list type="bullet">
    ///   <item><description>Total frames rendered (monotonic counter).</description></item>
    ///   <item><description>Live FPS — sliding 1-second window so the value
    ///   reflects actual emulation speed, not the chip's nominal refresh
    ///   rate. Updated at most once per second; reads in between return the
    ///   last computed value.</description></item>
    ///   <item><description>Last frame interval in milliseconds — the wall
    ///   clock gap between the two most recent <see cref="RecordFrame"/>
    ///   calls.</description></item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// Allocation-free on the hot path — backed by <see cref="Environment.TickCount64"/>
    /// (no Stopwatch, no DateTime, no Span). The tracker is a class so it can
    /// be composed by other chips without forcing them to expose mutable
    /// struct fields.
    /// </remarks>
    public sealed class FrameRateTracker
    {
        private long _lastFrameTickMs;
        private long _windowStartTickMs;
        private int _framesInWindow;

        /// <summary>Total frames recorded since construction or the most recent <see cref="Reset"/>.</summary>
        public long FrameCount { get; private set; }

        /// <summary>Live frames-per-second, measured over the previous one-second window. 0 until the first window completes.</summary>
        public double CurrentFPS { get; private set; }

        /// <summary>Wall-clock milliseconds between the two most recent <see cref="RecordFrame"/> calls. 0 for the first frame.</summary>
        public double LastFrameTimeMs { get; private set; }

        /// <summary>Frames the chip self-reports as dropped (decided by the chip, e.g., when the emulator is running behind real-time).</summary>
        public long DroppedFrames { get; private set; }

        /// <summary>
        /// Record that a frame has been completed. Increments
        /// <see cref="FrameCount"/>, refreshes <see cref="LastFrameTimeMs"/>,
        /// and recomputes <see cref="CurrentFPS"/> if a full second has
        /// elapsed since the window start.
        /// </summary>
        public void RecordFrame()
        {
            long now = Environment.TickCount64;

            // Frame-interval measurement.
            if (_lastFrameTickMs != 0)
            {
                LastFrameTimeMs = now - _lastFrameTickMs;
            }
            _lastFrameTickMs = now;

            FrameCount++;

            // Sliding-window FPS — update once per second.
            if (_windowStartTickMs == 0)
            {
                _windowStartTickMs = now;
                _framesInWindow = 1;
                return;
            }

            _framesInWindow++;
            long elapsed = now - _windowStartTickMs;
            if (elapsed >= 1000)
            {
                CurrentFPS = elapsed > 0 ? (_framesInWindow * 1000.0 / elapsed) : 0.0;
                _windowStartTickMs = now;
                _framesInWindow = 0;
            }
        }

        /// <summary>Record that the chip dropped a frame (skipped its render path because the host is behind real-time).</summary>
        public void RecordDroppedFrame() => DroppedFrames++;

        /// <summary>Wipe every counter — call from the chip's <c>Reset()</c>.</summary>
        public void Reset()
        {
            _lastFrameTickMs = 0;
            _windowStartTickMs = 0;
            _framesInWindow = 0;
            FrameCount = 0;
            CurrentFPS = 0.0;
            LastFrameTimeMs = 0.0;
            DroppedFrames = 0;
        }
    }
}
