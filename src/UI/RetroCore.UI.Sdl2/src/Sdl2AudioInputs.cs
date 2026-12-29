//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using RetroCore.Hosting.Abstractions;
using SDL3;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// retrocore-cli's recording devices through SDL's audio capture: the microphones and line
    /// inputs SDL sees, opened as one channel of 32-bit float at 44 100 Hz (SDL converts from
    /// whatever the device records).
    /// </summary>
    /// <remarks>
    /// Needs SDL's audio part started (<c>SDL_Init</c> with its audio part), which
    /// retrocore-cli does for its sound output. Nothing is opened until the person chooses a
    /// device (<c>audio.input</c>).
    /// </remarks>
    public sealed class Sdl2AudioInputs : IHostAudioInputs
    {
        // ── Fields ──

        /// <summary>The rate a recording device is opened at, in Hz.</summary>
        public const int CaptureSampleRate = 44100;

        // Samples SDL hands over per callback (about 12 ms).
        private const ushort CaptureFrames = 512;

        // ── Properties ──

        /// <inheritdoc/>
        public string? Unavailable => SDL.WasInit(SDL.InitFlags.Audio) == 0
            ? "SDL's sound part is not started, so no recording device can be opened."
            : null;

        // ── Public methods ──

        /// <inheritdoc/>
        public IReadOnlyList<string> DeviceNames()
        {
            List<string> names = new List<string>();
            if (Unavailable != null) return names;
            uint[]? devices = SDL.GetAudioRecordingDevices(out int count);
            for (int i = 0; devices != null && i < count; i++)
            {
                string? name = SDL.GetAudioDeviceName(devices[i]);
                if (!string.IsNullOrEmpty(name)) names.Add(name);
            }
            return names;
        }

        /// <inheritdoc/>
        public bool TryOpen(string name, out IAudioInputDevice? device, out string? problem)
        {
            device = null;
            problem = Unavailable;
            if (problem != null) return false;
            IReadOnlyList<string> names = DeviceNames();
            string? match = null;
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) { match = names[i]; break; }
            }
            if (match == null)
            {
                problem = "No recording device named '" + name + "'. audio.input.list shows the ones this computer has.";
                return false;
            }
            device = new Device(match);
            return true;
        }

        // The number SDL gives the recording device with a name now, or 0 when it is gone.
        private static uint Find(string name)
        {
            uint[]? devices = SDL.GetAudioRecordingDevices(out int count);
            for (int i = 0; devices != null && i < count; i++)
            {
                if (string.Equals(SDL.GetAudioDeviceName(devices[i]), name, StringComparison.Ordinal)) return devices[i];
            }
            return 0;
        }

        // ── Nested types ──

        // One SDL capture device; opened at Start, closed at Stop.
        private sealed class Device : IAudioInputDevice
        {
            private readonly string _name;

            // Held in a field so the collector cannot free it while SDL calls it.
            private SDL.AudioStreamCallback? _sdlCallback;
            private AudioCaptureCallback? _callback;
            private float[] _block = Array.Empty<float>();
            private IntPtr _stream;
            private string? _lastError;

            public Device(string name)
            {
                _name = name;
            }

            public int SampleRate => CaptureSampleRate;

            public bool IsRunning => _stream != IntPtr.Zero;

            public string? LastError => _lastError;

            public void Start(AudioCaptureCallback callback)
            {
                if (_stream != IntPtr.Zero) return;
                _callback = callback ?? throw new ArgumentNullException(nameof(callback));
                _sdlCallback = OnCapture;
                SDL.AudioSpec want = new SDL.AudioSpec
                {
                    Freq = CaptureSampleRate,
                    Format = SDL.AudioFormat.AudioF32LE,
                    Channels = 1,
                };
                _block = new float[CaptureFrames * 4];
                SDL.SetHint(SDL.Hints.AudioDeviceSampleFrames, CaptureFrames.ToString(CultureInfo.InvariantCulture));
                uint device = Find(_name);
                _stream = device == 0 ? IntPtr.Zero : SDL.OpenAudioDeviceStream(device, in want, _sdlCallback, IntPtr.Zero);
                if (_stream == IntPtr.Zero)
                {
                    _lastError = "SDL could not open the recording device '" + _name + "': " + SDL.GetError();
                    _callback = null;
                    _sdlCallback = null;
                    return;
                }
                SDL.ResumeAudioStreamDevice(_stream);
            }

            public void Stop()
            {
                IntPtr stream = _stream;
                _stream = IntPtr.Zero;
                if (stream != IntPtr.Zero)
                {
                    // Closes the device too, and waits for a callback that is running to end.
                    SDL.DestroyAudioStream(stream);
                }
                _callback = null;
                _sdlCallback = null;
            }

            public void Dispose()
            {
                Stop();
            }

            // SDL's capture thread: the stream holds what was recorded.
            private void OnCapture(IntPtr userdata, IntPtr stream, int additionalBytes, int totalBytes)
            {
                AudioCaptureCallback? callback = _callback;
                if (callback == null) return;
                while (true)
                {
                    int bytes = SDL.GetAudioStreamData(stream, MemoryMarshal.AsBytes(_block.AsSpan()), _block.Length * sizeof(float));
                    if (bytes <= 0) return;
                    callback(_block, bytes / sizeof(float));
                }
            }
        }
    }
}
