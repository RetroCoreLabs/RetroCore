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
    ///  - Avalonia desktop uses PortAudio (cross-platform Windows, Linux, macOS).
    ///  - A Blazor web host uses Web Audio.
    ///  - The SDL2 host uses the SDL audio device.
    ///
    /// The backend owns its own real-time thread; it pulls samples by calling the
    /// <see cref="AudioRenderCallback"/> handed to <see cref="Start"/>.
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
        /// Opens the device and begins pulling audio.
        /// </summary>
        /// <remarks>
        /// The backend calls <paramref name="callback"/> from its own real-time thread
        /// until <see cref="Stop"/> is invoked.
        /// </remarks>
        /// <param name="callback">
        /// The render handler the backend invokes to obtain samples.
        /// </param>
        void Start(AudioRenderCallback callback);

        /// <summary>
        /// Stops pulling audio and releases the device.
        /// </summary>
        /// <remarks>
        /// Safe to call when the device is already stopped.
        /// </remarks>
        void Stop();
    }
}
