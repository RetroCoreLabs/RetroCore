//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting
{
    /// <summary>
    /// Fills the supplied interleaved-stereo buffer with audio frames.
    /// </summary>
    /// <remarks>
    /// Each frame is two <see cref="float"/> samples, left then right. The audio backend
    /// invokes this from its own real-time callback thread, so the handler must be
    /// non-blocking and allocation-free.
    /// </remarks>
    /// <param name="interleavedStereo">
    /// Destination buffer; its length must be at least <paramref name="frameCount"/> times two.
    /// </param>
    /// <param name="frameCount">
    /// Number of stereo frames the backend wants filled this callback.
    /// </param>
    public delegate void AudioRenderCallback(float[] interleavedStereo, int frameCount);

    /// <summary>
    /// Abstraction over a concrete, platform-specific audio output device.
    /// </summary>
    /// <remarks>
    /// The emulation engine is UI- and platform-neutral: it produces samples through an
    /// <see cref="AudioPump"/> and knows nothing about how they reach the speakers. Each
    /// front end supplies its own implementation:
    ///  - The window program and retrocore-cli use SDL3.
    ///  - A Blazor web host uses Web Audio.
    ///
    /// The backend owns its own thread; it pulls samples from the pump handed to <see cref="Start"/>.
    /// </remarks>
    public interface IAudioOutput : System.IDisposable
    {
        /// <summary>
        /// Gets the sample rate the device runs at, in Hz (typically 44100).
        /// </summary>
        /// <value>
        /// The device sample rate in Hz.
        /// </value>
        int SampleRate { get; }

        /// <summary>
        /// Gets a value indicating whether the device is currently pulling audio.
        /// </summary>
        /// <value>
        /// <c>true</c> between <see cref="Start"/> and <see cref="Stop"/>; otherwise <c>false</c>.
        /// </value>
        bool IsRunning { get; }

        /// <summary>
        /// Gets why the device could not be started or stopped, or <c>null</c>.
        /// </summary>
        /// <value>
        /// The reason, in words a person can act on.
        /// </value>
        string? LastError { get; }

        /// <summary>
        /// Opens the device and begins pulling audio.
        /// </summary>
        /// <remarks>
        /// The backend calls <see cref="AudioPump.Fill"/> from its own thread until <see cref="Stop"/>
        /// is invoked. One that keeps frames in a queue of its own reports them with
        /// <see cref="AudioPump.SetDeviceBacklog"/>. When it cannot start, <see cref="IsRunning"/> stays
        /// false and <see cref="LastError"/> says why.
        /// </remarks>
        /// <param name="pump">
        /// Where the samples come from.
        /// </param>
        void Start(AudioPump pump);

        /// <summary>
        /// Stops pulling audio and releases the device.
        /// </summary>
        /// <remarks>
        /// Safe to call when the device is already stopped.
        /// </remarks>
        void Stop();
    }
}
