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

using PortAudioSharp;

namespace RetroCore.Desktop.Audio
{
    /// <summary>
    /// The desktop app's recording devices through PortAudio: every device with an input channel,
    /// opened as one channel of 32-bit float at the device's own default rate.
    /// </summary>
    /// <remarks>
    /// <para>PortAudio lists a device once for each Windows sound system that reaches it (MME,
    /// DirectSound, WASAPI ...), with the same name; the second and later get " #2", " #3" in the
    /// order PortAudio lists them, so each name picks one entry.</para>
    /// <para>Nothing is opened until the person chooses a device (<c>audio.input</c> or the
    /// settings window). A device that cannot be opened is reported, never thrown: sound is not
    /// essential, as with <see cref="PortAudioOutput"/>.</para>
    /// </remarks>
    public sealed class PortAudioInputs : IHostAudioInputs
    {
        // ── Fields ──

        // Samples PortAudio hands over per callback.
        private const uint FramesPerBuffer = 512u;

        private string? _unavailable;

        // ── Properties ──

        /// <inheritdoc/>
        public string? Unavailable => _unavailable;

        // ── Public methods ──

        /// <inheritdoc/>
        public IReadOnlyList<string> DeviceNames()
        {
            List<string> names = new List<string>();
            List<int> indexes = new List<int>();
            List<double> rates = new List<double>();
            List<double> latencies = new List<double>();
            Enumerate(names, indexes, rates, latencies);
            return names;
        }

        /// <inheritdoc/>
        public bool TryOpen(string name, out IAudioInputDevice? device, out string? problem)
        {
            device = null;
            List<string> names = new List<string>();
            List<int> indexes = new List<int>();
            List<double> rates = new List<double>();
            List<double> latencies = new List<double>();
            Enumerate(names, indexes, rates, latencies);
            if (_unavailable != null)
            {
                problem = _unavailable;
                return false;
            }
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    device = new Device(names[i], indexes[i], (int)Math.Round(rates[i]), latencies[i]);
                    problem = null;
                    return true;
                }
            }
            problem = "No recording device named '" + name + "'. audio.input.list shows the ones this computer has.";
            return false;
        }

        // ── Private methods ──

        // Every device with an input channel, with unique names.
        private void Enumerate(List<string> names, List<int> indexes, List<double> rates, List<double> latencies)
        {
            bool initialized = false;
            try
            {
                PortAudio.LoadNativeLibrary();
                PortAudio.Initialize();
                initialized = true;
                int count = PortAudio.DeviceCount;
                for (int i = 0; i < count; i++)
                {
                    DeviceInfo info = PortAudio.GetDeviceInfo(i);
                    if (info.maxInputChannels < 1) continue;
                    names.Add(Unique(names, info.name ?? ("Recording device " + i)));
                    indexes.Add(i);
                    rates.Add(info.defaultSampleRate > 0 ? info.defaultSampleRate : 44100.0);
                    latencies.Add(info.defaultLowInputLatency);
                }
                _unavailable = null;
            }
            catch (Exception ex)
            {
                // PortAudio missing (no native library) or not starting: say why, list nothing.
                _unavailable = "PortAudio could not list the recording devices: " + ex.Message;
            }
            finally
            {
                if (initialized)
                {
                    PortAudio.Terminate();
                }
            }
        }

        private static string Unique(List<string> names, string name)
        {
            string candidate = name;
            int n = 1;
            while (Contains(names, candidate))
            {
                n++;
                candidate = name + " #" + n;
            }
            return candidate;
        }

        private static bool Contains(List<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // ── Nested types ──

        // One PortAudio input stream; opened at Start, closed at Stop.
        private sealed class Device : IAudioInputDevice
        {
            private readonly string _name;
            private readonly int _index;
            private readonly int _sampleRate;
            private readonly double _latency;

            // Held in a field so the collector cannot free it while PortAudio calls it.
            private PortAudioSharp.Stream.Callback? _paCallback;
            private PortAudioSharp.Stream? _stream;
            private AudioCaptureCallback? _callback;
            private float[] _block = Array.Empty<float>();
            private bool _initialized;
            private string? _lastError;

            public Device(string name, int index, int sampleRate, double latency)
            {
                _name = name;
                _index = index;
                _sampleRate = sampleRate;
                _latency = latency;
            }

            public int SampleRate => _sampleRate;

            public bool IsRunning => _stream != null;

            public string? LastError => _lastError;

            public void Start(AudioCaptureCallback callback)
            {
                if (_stream != null) return;
                _callback = callback ?? throw new ArgumentNullException(nameof(callback));
                _lastError = null;
                try
                {
                    PortAudio.LoadNativeLibrary();
                    PortAudio.Initialize();
                    _initialized = true;
                    StreamParameters inParams = new StreamParameters
                    {
                        device = _index,
                        channelCount = 1,
                        sampleFormat = SampleFormat.Float32,
                        suggestedLatency = _latency,
                        hostApiSpecificStreamInfo = IntPtr.Zero,
                    };
                    _block = new float[FramesPerBuffer * 4];
                    _paCallback = OnCapture;
                    _stream = new PortAudioSharp.Stream(
                        inParams: inParams,
                        outParams: null,
                        sampleRate: _sampleRate,
                        framesPerBuffer: FramesPerBuffer,
                        streamFlags: StreamFlags.ClipOff,
                        callback: _paCallback,
                        userData: null);
                    _stream.Start();
                }
                catch (Exception ex)
                {
                    // Not essential: the reason is kept for the caller to report.
                    _lastError = "PortAudio could not start '" + _name + "': " + ex.Message;
                    Stop();
                }
            }

            public void Stop()
            {
                PortAudioSharp.Stream? stream = _stream;
                _stream = null;
                if (stream != null)
                {
                    try
                    {
                        stream.Stop();
                        stream.Close();
                        stream.Dispose();
                    }
                    catch (Exception ex)
                    {
                        _lastError = "PortAudio stop failed: " + ex.Message;
                    }
                }
                _callback = null;
                _paCallback = null;
                if (_initialized)
                {
                    _initialized = false;
                    try
                    {
                        PortAudio.Terminate();
                    }
                    catch (Exception ex)
                    {
                        _lastError = "PortAudio terminate failed: " + ex.Message;
                    }
                }
            }

            public void Dispose()
            {
                Stop();
            }

            // PortAudio's real-time thread: the input buffer holds what was recorded.
            private StreamCallbackResult OnCapture(
                IntPtr input,
                IntPtr output,
                uint frameCount,
                ref StreamCallbackTimeInfo timeInfo,
                StreamCallbackFlags statusFlags,
                IntPtr userDataPtr)
            {
                AudioCaptureCallback? callback = _callback;
                if (callback == null || input == IntPtr.Zero) return StreamCallbackResult.Continue;
                int count = (int)frameCount;
                if (count > _block.Length) count = _block.Length;
                Marshal.Copy(input, _block, 0, count);
                callback(_block, count);
                return StreamCallbackResult.Continue;
            }
        }
    }
}
