//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting
{
    /// <summary>
    /// Bridges the currently-attached machine's sound mixer to an <see cref="IAudioOutput"/>.
    /// </summary>
    /// <remarks>
    /// The pump exists so the audio backend and the emulation engine never reference each
    /// other directly. The backend's real-time thread calls <see cref="Fill"/>; the engine
    /// swaps the active mixer in and out through <see cref="SetMixer"/> as machines attach
    /// and detach. When no mixer is set the pump emits silence, so the backend can keep
    /// running across a machine switch without a glitch or a null check of its own.
    ///
    /// <see cref="SetMixer"/> runs on the engine/UI thread while <see cref="Fill"/> runs on
    /// the audio thread; the single reference is published through a <c>volatile</c> field so
    /// the audio thread always sees a consistent mixer instance (reference writes are atomic).
    /// </remarks>
    public sealed class AudioPump
    {
        /// <summary>
        /// The mixer to pull from, or <c>null</c> for silence. Written by the engine thread,
        /// read by the audio thread — kept <c>volatile</c> for safe cross-thread publication.
        /// </summary>
        private volatile ISoundMixer? _mixer;

        /// <summary>
        /// Master linear gain in 0..1, applied to the rendered buffer. Written by the UI thread,
        /// read by the audio thread — <c>volatile</c> for safe cross-thread publication.
        /// </summary>
        private volatile float _gain = 1.0f;

        /// <summary>
        /// Whether output is muted (forces the rendered buffer to silence). Written by the UI
        /// thread, read by the audio thread — <c>volatile</c> for safe cross-thread publication.
        /// </summary>
        private volatile bool _muted;

        /// <summary>
        /// When <see cref="Fill"/> last pulled from a mixer, in milliseconds on <see cref="Clock"/>;
        /// long ago when it never did. Written by the audio thread, read by the engine thread through
        /// <see cref="System.Threading.Volatile"/>.
        /// </summary>
        private double _lastPullMs = double.NegativeInfinity;

        /// <summary>
        /// Gets or sets the clock the pulls are timed by: the one of the engine this belongs to.
        /// </summary>
        internal HostClock Clock { get; set; } = new HostClock();

        /// <summary>
        /// Gets how many stereo frames the machine has ready for the device.
        /// </summary>
        /// <value>
        /// The frames in the mixer's buffer; the largest number for a mixer that does not count them,
        /// and for no mixer, whose silence is always ready.
        /// </value>
        public int FramesReady
        {
            get { return _mixer is IAudioStatistics statistics ? statistics.FramesReady : int.MaxValue; }
        }

        /// <summary>
        /// Tells the mixer how many frames wait in the device's own queue, so they count as buffered
        /// sound (<see cref="IAudioStatistics.DeviceBacklog"/>).
        /// </summary>
        /// <param name="frames">
        /// The frames.
        /// </param>
        public void SetDeviceBacklog(int frames)
        {
            if (_mixer is IAudioStatistics statistics)
            {
                statistics.DeviceBacklog = frames;
            }
        }

        /// <summary>
        /// Whether the audio device has pulled from the mixer within the last
        /// <paramref name="withinMs"/> milliseconds.
        /// </summary>
        /// <remarks>
        /// The engine uses this to decide which clock paces the machine: while the device is pulling,
        /// the device's own sample clock does; when it is not (no device, device failed, stream
        /// stopped), the wall clock does.
        /// </remarks>
        /// <param name="withinMs">
        /// How recent the last pull must be, in milliseconds.
        /// </param>
        /// <returns>
        /// <c>true</c> when a pull happened in that time.
        /// </returns>
        public bool IsPulling(int withinMs)
        {
            return Clock.NowMs - System.Threading.Volatile.Read(ref _lastPullMs) <= withinMs;
        }

        /// <summary>
        /// Gets or sets the master volume as a linear gain in the range 0..1.
        /// </summary>
        /// <remarks>
        /// Applied to every rendered frame; the mixer still advances at full level when the gain is
        /// reduced (this is a downstream attenuator, not a pause). Values are clamped to 0..1.
        /// </remarks>
        /// <value>
        /// The master gain.
        /// </value>
        public float Volume
        {
            get { return _gain; }
            set { _gain = value < 0.0f ? 0.0f : (value > 1.0f ? 1.0f : value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the output is muted.
        /// </summary>
        /// <remarks>
        /// Muting zeroes the output buffer but does not stop the mixer, so unmuting resumes
        /// instantly in sync with the running machine.
        /// </remarks>
        /// <value>
        /// <c>true</c> when muted.
        /// </value>
        public bool Muted
        {
            get { return _muted; }
            set { _muted = value; }
        }

        /// <summary>
        /// Sets the mixer the audio backend pulls from, or clears it to emit silence.
        /// </summary>
        /// <remarks>
        /// Called by the engine when a machine with audio attaches (pass its
        /// <see cref="IAudioMachine.Mixer"/>) or detaches (pass <c>null</c>).
        /// </remarks>
        /// <param name="mixer">
        /// The active machine's sound mixer, or <c>null</c> to produce silence.
        /// </param>
        public void SetMixer(ISoundMixer? mixer)
        {
            _mixer = mixer;
        }

        /// <summary>
        /// Renders one audio callback's worth of frames into <paramref name="interleavedStereo"/>.
        /// </summary>
        /// <remarks>
        /// Called by the <see cref="IAudioOutput"/> from its own thread. Forwards to the active mixer's
        /// <see cref="ISoundMixer.Render"/>; with no mixer it zero-fills, which the device
        /// plays as silence.
        /// </remarks>
        /// <param name="interleavedStereo">
        /// Destination buffer; its length must be at least <paramref name="frameCount"/> times two.
        /// </param>
        /// <param name="frameCount">
        /// Number of stereo frames to render.
        /// </param>
        public void Fill(float[] interleavedStereo, int frameCount)
        {
            ISoundMixer? mixer = _mixer;
            if (mixer == null)
            {
                // No machine / no audio: hand the device silence so it keeps streaming.
                Array.Clear(interleavedStereo, 0, frameCount * 2);
                return;
            }

            mixer.Render(interleavedStereo, 0, frameCount);
            System.Threading.Volatile.Write(ref _lastPullMs, Clock.NowMs);

            // Apply the master volume / mute downstream of the mixer.
            float gain = _muted ? 0.0f : _gain;
            if (gain == 1.0f)
            {
                // Full volume — leave the rendered samples untouched (the common case).
                return;
            }

            int sampleCount = frameCount * 2;
            if (gain == 0.0f)
            {
                Array.Clear(interleavedStereo, 0, sampleCount);
                return;
            }

            for (int i = 0; i < sampleCount; i++)
            {
                interleavedStereo[i] *= gain;
            }
        }
    }
}
