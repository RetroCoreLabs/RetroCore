//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RetroCore.Hosting.Abstractions;
using SDL2;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// retrocore-cli's recording devices through SDL's audio capture: the microphones and line
    /// inputs SDL sees, opened as one channel of 32-bit float at 44 100 Hz (SDL converts from
    /// whatever the device records).
    /// </summary>
    /// <remarks>
    /// Needs SDL's audio part started (<c>SDL_Init</c> with <c>SDL_INIT_AUDIO</c>), which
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
        public string? Unavailable => (SDL.SDL_WasInit(SDL.SDL_INIT_AUDIO) & SDL.SDL_INIT_AUDIO) == 0
            ? "SDL's sound part is not started, so no recording device can be opened."
            : null;

        // ── Public methods ──

        /// <inheritdoc/>
        public IReadOnlyList<string> DeviceNames()
        {
            List<string> names = new List<string>();
            if (Unavailable != null) return names;
            int count = SDL.SDL_GetNumAudioDevices(1);
            for (int i = 0; i < count; i++)
            {
                string? name = SDL.SDL_GetAudioDeviceName(i, 1);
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

        // ── Nested types ──

        // One SDL capture device; opened at Start, closed at Stop.
        private sealed class Device : IAudioInputDevice
        {
            private readonly string _name;

            // Held in a field so the collector cannot free it while SDL calls it.
            private SDL.SDL_AudioCallback? _sdlCallback;
            private AudioCaptureCallback? _callback;
            private float[] _block = Array.Empty<float>();
            private uint _id;
            private string? _lastError;

            public Device(string name)
            {
                _name = name;
            }

            public int SampleRate => CaptureSampleRate;

            public bool IsRunning => _id != 0;

            public string? LastError => _lastError;

            public void Start(AudioCaptureCallback callback)
            {
                if (_id != 0) return;
                _callback = callback ?? throw new ArgumentNullException(nameof(callback));
                _sdlCallback = OnCapture;
                SDL.SDL_AudioSpec want = new SDL.SDL_AudioSpec
                {
                    freq = CaptureSampleRate,
                    format = SDL.AUDIO_F32,
                    channels = 1,
                    samples = CaptureFrames,
                    callback = _sdlCallback,
                };
                _block = new float[CaptureFrames * 4];
                _id = SDL.SDL_OpenAudioDevice(_name, 1, ref want, out _, 0);
                if (_id == 0)
                {
                    _lastError = "SDL could not open the recording device '" + _name + "': " + SDL.SDL_GetError();
                    _callback = null;
                    _sdlCallback = null;
                    return;
                }
                SDL.SDL_PauseAudioDevice(_id, 0);
            }

            public void Stop()
            {
                uint id = _id;
                _id = 0;
                if (id != 0)
                {
                    // Closing waits for a callback that is running to end.
                    SDL.SDL_CloseAudioDevice(id);
                }
                _callback = null;
                _sdlCallback = null;
            }

            public void Dispose()
            {
                Stop();
            }

            // SDL's capture thread: the stream holds what was recorded.
            private void OnCapture(IntPtr userdata, IntPtr stream, int lenBytes)
            {
                AudioCaptureCallback? callback = _callback;
                if (callback == null) return;
                int count = lenBytes / sizeof(float);
                if (count > _block.Length) count = _block.Length;
                Marshal.Copy(stream, _block, 0, count);
                callback(_block, count);
            }
        }
    }
}
