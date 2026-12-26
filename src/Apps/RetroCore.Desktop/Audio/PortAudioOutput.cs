//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.InteropServices;

using RetroCore.Hosting;

using PortAudioSharp;

namespace RetroCore.Desktop.Audio
{
    /// <summary>
    /// Cross-platform (Windows/Linux/macOS) <see cref="IAudioOutput"/> backed by PortAudio.
    /// </summary>
    /// <remarks>
    /// PortAudio owns its own real-time output thread and pulls samples by invoking the native
    /// stream callback. The callback forwards into the engine's <see cref="AudioPump.Fill"/>
    /// (handed in as an <see cref="AudioRenderCallback"/>), copies the resulting interleaved-stereo
    /// floats into PortAudio's output buffer, and returns. No SDL2 dependency — this is the desktop
    /// answer to the same hand-off the SDL host gets from the SDL audio device.
    ///
    /// Audio is treated as non-essential: if no device is present or the device cannot be opened
    /// (headless CI box, locked exclusive device, missing native library) the failure is captured in
    /// <see cref="LastError"/> and the app keeps running silently rather than crashing. The reason is
    /// reported to the caller, never swallowed without trace.
    /// </remarks>
    public sealed class PortAudioOutput : IAudioOutput
    {
        /// <summary>Device sample rate in Hz (interleaved stereo float32).</summary>
        private readonly int _sampleRate;

        /// <summary>Frames PortAudio requests per callback (fixed block for predictable latency).</summary>
        private readonly uint _framesPerBuffer;

        /// <summary>
        /// The native stream callback delegate. Held in a field so the GC cannot collect it while
        /// PortAudio still holds the unmanaged function pointer — a collected delegate would crash
        /// the audio thread the next time PortAudio calls back.
        /// </summary>
        private PortAudioSharp.Stream.Callback? _paCallback;

        /// <summary>The open PortAudio stream, or <c>null</c> when stopped.</summary>
        private PortAudioSharp.Stream? _stream;

        /// <summary>The engine render callback to pull samples from, or <c>null</c> when stopped.</summary>
        private AudioRenderCallback? _render;

        /// <summary>
        /// Reused interleaved-stereo scratch buffer. Written only on the audio thread (single
        /// writer), grown in place when a callback asks for more frames than seen so far.
        /// </summary>
        private float[] _scratch = Array.Empty<float>();

        /// <summary>Whether <see cref="PortAudio.Initialize"/> succeeded and needs a matching terminate.</summary>
        private bool _initialized;

        /// <summary>Whether the device is currently streaming.</summary>
        private bool _running;

        /// <summary>Last error message from a failed start or teardown, or <c>null</c> if none.</summary>
        private string? _lastError;

        /// <summary>
        /// Initializes a new PortAudio output at the given rate and block size.
        /// </summary>
        /// <param name="sampleRate">
        /// Device sample rate in Hz. Defaults to 44100, matching the machine sound mixers.
        /// </param>
        /// <param name="framesPerBuffer">
        /// Stereo frames PortAudio requests per callback. Defaults to 512 (~11.6 ms at 44.1 kHz).
        /// </param>
        public PortAudioOutput(int sampleRate = 44100, uint framesPerBuffer = 512u)
        {
            _sampleRate = sampleRate;
            _framesPerBuffer = framesPerBuffer;
        }

        /// <summary>
        /// Gets the sample rate the device runs at, in Hz.
        /// </summary>
        /// <value>
        /// The device sample rate in Hz.
        /// </value>
        public int SampleRate
        {
            get { return _sampleRate; }
        }

        /// <summary>
        /// Gets a value indicating whether the device is currently pulling audio.
        /// </summary>
        /// <value>
        /// <c>true</c> while streaming; otherwise <c>false</c>.
        /// </value>
        public bool IsRunning
        {
            get { return _running; }
        }

        /// <summary>
        /// Gets the reason the device failed to start or tear down, or <c>null</c> when none.
        /// </summary>
        /// <value>
        /// The last error message, surfaced so the shell can report silent-audio conditions.
        /// </value>
        public string? LastError
        {
            get { return _lastError; }
        }

        /// <summary>
        /// Opens the default output device and begins pulling audio through <paramref name="callback"/>.
        /// </summary>
        /// <remarks>
        /// On any failure the device is left stopped, <see cref="LastError"/> records the reason, and
        /// no exception escapes — audio is optional and must never take the app down.
        /// </remarks>
        /// <param name="callback">
        /// The engine render handler PortAudio invokes from its real-time thread.
        /// </param>
        public void Start(AudioRenderCallback callback)
        {
            if (_running)
            {
                return;
            }

            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            _render = callback;
            _lastError = null;

            try
            {
                PortAudio.LoadNativeLibrary();
                PortAudio.Initialize();
                _initialized = true;

                int device = PortAudio.DefaultOutputDevice;
                if (device == PortAudio.NoDevice)
                {
                    _lastError = "PortAudio: no default audio output device.";
                    Cleanup();
                    return;
                }

                DeviceInfo info = PortAudio.GetDeviceInfo(device);
                StreamParameters outParams = new StreamParameters
                {
                    device = device,
                    channelCount = 2,
                    sampleFormat = SampleFormat.Float32,
                    suggestedLatency = info.defaultLowOutputLatency,
                    hostApiSpecificStreamInfo = IntPtr.Zero,
                };

                // Root the delegate (see field doc) before handing its pointer to PortAudio.
                _paCallback = OnPortAudioCallback;
                _stream = new PortAudioSharp.Stream(
                    inParams: null,
                    outParams: outParams,
                    sampleRate: _sampleRate,
                    framesPerBuffer: _framesPerBuffer,
                    streamFlags: StreamFlags.ClipOff,
                    callback: _paCallback,
                    userData: null);

                _stream.Start();
                _running = true;
            }
            catch (Exception ex)
            {
                // Non-essential: a missing/locked device must not crash the app. Record + stay silent.
                _lastError = "PortAudio start failed: " + ex.Message;
                Cleanup();
            }
        }

        /// <summary>
        /// Stops streaming and releases the device.
        /// </summary>
        /// <remarks>
        /// Safe to call when already stopped.
        /// </remarks>
        public void Stop()
        {
            Cleanup();
        }

        /// <summary>
        /// Releases the device, stopping the stream if it is still open.
        /// </summary>
        public void Dispose()
        {
            Cleanup();
        }

        /// <summary>
        /// PortAudio real-time callback: pull a block from the engine and copy it to the device buffer.
        /// </summary>
        /// <param name="input">
        /// Input buffer pointer (unused — output-only stream).
        /// </param>
        /// <param name="output">
        /// Native destination buffer for interleaved-stereo float32 samples.
        /// </param>
        /// <param name="frameCount">
        /// Number of stereo frames PortAudio wants this callback.
        /// </param>
        /// <param name="timeInfo">
        /// PortAudio timing info (unused).
        /// </param>
        /// <param name="statusFlags">
        /// PortAudio status flags (unused; under/overflow is tolerated).
        /// </param>
        /// <param name="userDataPtr">
        /// User data pointer (unused).
        /// </param>
        /// <returns>
        /// <see cref="StreamCallbackResult.Continue"/> to keep the stream running.
        /// </returns>
        private StreamCallbackResult OnPortAudioCallback(
            IntPtr input,
            IntPtr output,
            uint frameCount,
            ref StreamCallbackTimeInfo timeInfo,
            StreamCallbackFlags statusFlags,
            IntPtr userDataPtr)
        {
            int frames = (int)frameCount;
            int floats = frames * 2;

            // Grow the reused scratch buffer if this callback wants a larger block than ever before.
            if (_scratch.Length < floats)
            {
                _scratch = new float[floats];
            }

            AudioRenderCallback? render = _render;
            if (render != null)
            {
                render(_scratch, frames);
            }
            else
            {
                Array.Clear(_scratch, 0, floats);
            }

            // Copy the interleaved-stereo floats into PortAudio's unmanaged output buffer.
            Marshal.Copy(_scratch, 0, output, floats);
            return StreamCallbackResult.Continue;
        }

        /// <summary>
        /// Stops + closes the stream and terminates PortAudio, recording any teardown error.
        /// </summary>
        private void Cleanup()
        {
            _running = false;
            _render = null;

            if (_stream != null)
            {
                try
                {
                    _stream.Stop();
                    _stream.Close();
                    _stream.Dispose();
                }
                catch (Exception ex)
                {
                    _lastError = "PortAudio stop failed: " + ex.Message;
                }

                _stream = null;
            }

            _paCallback = null;

            if (_initialized)
            {
                try
                {
                    PortAudio.Terminate();
                }
                catch (Exception ex)
                {
                    _lastError = "PortAudio terminate failed: " + ex.Message;
                }

                _initialized = false;
            }
        }
    }
}
