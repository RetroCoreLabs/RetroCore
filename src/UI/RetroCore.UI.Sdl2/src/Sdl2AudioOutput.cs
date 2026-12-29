//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using RetroCore.Hosting;
using RetroCore.Hosting.Gamepads;
using SDL3;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// Plays the machine's sound on the computer's default sound device through SDL3.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the sound is handed over ahead of time</b></para>
    /// SDL can also call the program each time the device needs samples. The runtime stops every
    /// thread that runs .NET code while it clears its memory, up to 30 ms measured on 29 December
    /// 2026, and such a call then waits too: the device runs dry and a hole is heard. So a thread of
    /// this class keeps <see cref="FramesAhead"/> frames in SDL's own queue, and SDL plays on by itself
    /// during such a stop.
    /// <para><b>No extra delay</b></para>
    /// The frames that wait in SDL are reported to the pump, and the engine counts them as part of the
    /// buffer it keeps filled. So they are taken from the machine's sound buffer, not added to it.
    /// </remarks>
    public sealed class Sdl2AudioOutput : IAudioOutput
    {
        // ── Fields ──

        private readonly object _gate = new object();
        private AudioPump? _pump;
        private Thread? _thread;
        private volatile bool _stop;
        private IntPtr _stream;
        private string? _lastError;
        private long _ranDry;

        // ── Constants ──

        /// <summary>The rate the samples are made at, in Hz; SDL changes it for the device.</summary>
        public const int OutputSampleRate = 44100;

        /// <summary>
        /// Frames kept waiting in SDL: about 46 ms, longer than the longest stop measured (30 ms)
        /// plus one wait of the thread.
        /// </summary>
        public const int FramesAhead = 2048;

        /// <summary>
        /// With no more than this many frames left in SDL, about 12 ms, a block is handed over even
        /// when the machine has not made enough samples for it.
        /// </summary>
        public const int FramesAtLeast = 512;

        // Frames handed over at a time (about 6 ms).
        private const int BlockFrames = 256;

        // Bytes of one frame: two sides of 32-bit float.
        private const int FrameBytes = sizeof(float) * 2;

        // The time between two looks at SDL's queue, in milliseconds.
        private const int LookEveryMs = 3;

        // Frames the device takes at a time, the same as the program has always asked for.
        private const int DeviceFrames = 512;

        // ── Properties ──

        /// <inheritdoc/>
        public int SampleRate => OutputSampleRate;

        /// <inheritdoc/>
        public bool IsRunning => _stream != IntPtr.Zero;

        /// <inheritdoc/>
        public string? LastError => _lastError;

        /// <summary>
        /// Gets what the sound device itself runs at, in words; empty while nothing plays.
        /// </summary>
        public string DeviceText
        {
            get
            {
                if (_stream == IntPtr.Zero) return string.Empty;
                SDL.GetAudioDeviceFormat(SDL.GetAudioStreamDevice(_stream), out SDL.AudioSpec device, out int frames);
                return device.Freq + " Hz, " + device.Channels + "ch, buffer " + frames + " frames";
            }
        }

        /// <summary>
        /// Gets how many times SDL's queue was found empty while the sound played: each may be heard as
        /// a hole.
        /// </summary>
        public long TimesRunDry => Interlocked.Read(ref _ranDry);

        // ── Public methods ──

        /// <inheritdoc/>
        public void Start(AudioPump pump)
        {
            if (pump == null) throw new ArgumentNullException(nameof(pump));
            lock (_gate)
            {
                if (_stream != IntPtr.Zero) return;
                _lastError = null;
                if (!SdlParts.Start(SDL.InitFlags.Audio, out string problem))
                {
                    _lastError = "The sound could not be started: " + problem;
                    return;
                }

                SDL.AudioSpec want = new SDL.AudioSpec
                {
                    Freq = OutputSampleRate,
                    Format = SDL.AudioFormat.AudioF32LE,
                    Channels = 2,
                };
                SDL.SetHint(SDL.Hints.AudioDeviceSampleFrames, DeviceFrames.ToString(CultureInfo.InvariantCulture));
                IntPtr stream = SDL.OpenAudioDeviceStream(SDL.AudioDeviceDefaultPlayback, in want, null, IntPtr.Zero);
                if (stream == IntPtr.Zero)
                {
                    _lastError = "The sound device could not be opened: " + SDL.GetError();
                    SdlParts.Stop(SDL.InitFlags.Audio);
                    return;
                }

                _pump = pump;
                _stream = stream;
                _stop = false;
                SDL.ResumeAudioStreamDevice(stream);
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "RetroCore sound",
                    Priority = ThreadPriority.AboveNormal,
                };
                _thread.Start();
            }
        }

        /// <inheritdoc/>
        public void Stop()
        {
            lock (_gate)
            {
                if (_stream == IntPtr.Zero) return;
                _stop = true;
                _thread?.Join();
                _thread = null;
                // Closes the device too.
                SDL.DestroyAudioStream(_stream);
                _stream = IntPtr.Zero;
                _pump?.SetDeviceBacklog(0);
                _pump = null;
                SdlParts.Stop(SDL.InitFlags.Audio);
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Stop();
        }

        /// <summary>
        /// Says whether the next block may be handed to SDL now.
        /// </summary>
        /// <param name="waiting">Frames that wait in SDL.</param>
        /// <param name="ready">Frames the machine has ready.</param>
        /// <returns>
        /// True when SDL has room and the machine has a whole block, or when SDL is about to run dry.
        /// </returns>
        public static bool MayHandOver(int waiting, int ready)
        {
            if (waiting <= FramesAtLeast) return true;
            return waiting < FramesAhead && ready >= BlockFrames;
        }

        // ── Private methods ──

        // The thread: keeps SDL's queue filled until Stop.
        private void Run()
        {
            AudioPump pump = _pump!;
            float[] block = new float[BlockFrames * 2];
            bool played = false;
            while (!_stop)
            {
                int waiting = SDL.GetAudioStreamQueued(_stream) / FrameBytes;
                if (played && waiting == 0) Interlocked.Increment(ref _ranDry);
                while (MayHandOver(waiting, pump.FramesReady))
                {
                    pump.Fill(block, BlockFrames);
                    if (!SDL.PutAudioStreamData(_stream, MemoryMarshal.AsBytes(block.AsSpan()), block.Length * sizeof(float))) break;
                    waiting += BlockFrames;
                    played = true;
                }

                pump.SetDeviceBacklog(waiting);
                Thread.Sleep(LookEveryMs);
            }
        }
    }
}
