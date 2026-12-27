//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Works out when the engine's next frame is due, so a machine keeps its speed over time and not
    /// only frame by frame.
    /// </summary>
    /// <remarks>
    /// Each frame is due one frame after the LAST frame was due, not after it ended. A wait that ends
    /// late, or the part of a millisecond a sleep cannot do, is then made up by the next frame instead
    /// of being added on top. The engine used to wait out each frame by itself and dropped that part
    /// every time: a C64 without a sound device ran 3.75 % too fast (measured 2026-12-27).
    /// <para>
    /// It only counts; it neither reads a clock nor sleeps, so tests can give it any times.
    /// </para>
    /// </remarks>
    public sealed class FramePacer
    {
        /// <summary>
        /// How far behind the due time may fall before the loss is accepted, in milliseconds. Below
        /// it the machine catches up by running frames without a wait; a longer stall (the computer
        /// slept, a slow disk) must not be followed by a long burst of speed.
        /// </summary>
        public const double MaxBehindMs = 100.0;

        /// <summary>
        /// The most a frame is made longer or shorter to follow the sound device: half a percent. The
        /// quartz clocks involved differ far less than that, and as a change of pitch it is about a
        /// twelfth of a semitone.
        /// </summary>
        public const double MaxSoundCorrection = 0.005;

        /// <summary>
        /// The correction for a buffer that is off by the whole target: one percent. The limit above is
        /// reached at half the target, and near the target the correction is small, so it settles
        /// instead of swinging.
        /// </summary>
        private const double SoundCorrectionPerTarget = 0.01;

        /// <summary>When the next frame is due, in the caller's milliseconds.</summary>
        private double _dueMs;

        /// <summary>Whether <see cref="_dueMs"/> holds a time.</summary>
        private bool _started;

        /// <summary>
        /// Adds a frame and says how long to wait before the next one.
        /// </summary>
        /// <param name="startMs">When this frame started; counted from only after <see cref="Restart"/>.</param>
        /// <param name="nowMs">The time now, on the same clock.</param>
        /// <param name="frameMs">How long the frame should last.</param>
        /// <returns>
        /// The wait in milliseconds; 0 when the next frame is due already.
        /// </returns>
        public double NextWait(double startMs, double nowMs, double frameMs)
        {
            if (!_started)
            {
                _dueMs = startMs;
                _started = true;
            }

            _dueMs += frameMs;
            if (nowMs - _dueMs > MaxBehindMs)
            {
                _dueMs = nowMs;
            }

            return _dueMs > nowMs ? _dueMs - nowMs : 0.0;
        }

        /// <summary>
        /// Forgets the due time: the next frame is counted from its own start.
        /// </summary>
        public void Restart()
        {
            _started = false;
        }

        /// <summary>
        /// Makes a frame a little longer or shorter so the sound buffer goes towards its target.
        /// </summary>
        /// <param name="frameMs">How long the frame should last by the machine's clock.</param>
        /// <param name="buffered">Samples waiting for the sound device.</param>
        /// <param name="target">Samples that should be waiting.</param>
        /// <returns>
        /// The frame's length: longer when the buffer holds too much, shorter when it holds too little,
        /// by at most <see cref="MaxSoundCorrection"/>.
        /// </returns>
        public static double FollowSound(double frameMs, int buffered, int target)
        {
            double off = (buffered - target) / (double)target;
            return frameMs * (1.0 + Math.Clamp(off * SoundCorrectionPerTarget, -MaxSoundCorrection, MaxSoundCorrection));
        }
    }
}
