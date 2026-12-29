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
    /// Left out are the <see cref="FramesAtLeast"/> the device takes next: they cannot help a machine
    /// that is late.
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
        /// What the device takes at a time, about 12 ms. With less than this left in SDL the rest is
        /// filled up with silence when the machine has made nothing more.
        /// </summary>
        public const int FramesAtLeast = DeviceFrames;

        /// <summary>
        /// Most frames handed over at a time (about 6 ms).
        /// </summary>
        public const int BlockFrames = 256;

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
        /// Says how many frames to hand to SDL now.
        /// </summary>
        /// <remarks>
        /// Silence is added as late and as little as possible: on a computer too busy for the machine,
        /// every frame of it is heard as a hole.
        /// </remarks>
        /// <param name="waiting">Frames that wait in SDL.</param>
        /// <param name="ready">Frames the machine has ready.</param>
        /// <returns>
        /// The frames, 0 for none now. More than <paramref name="ready"/> only when the machine has
        /// nothing and the device would run dry.
        /// </returns>
        public static int FramesToHandOver(int waiting, int ready)
        {
            if (waiting >= FramesAhead) return 0;
            if (ready >= BlockFrames) return BlockFrames;
            if (waiting >= FramesAtLeast) return 0;
            return ready > 0 ? ready : Math.Min(FramesAtLeast - waiting, BlockFrames);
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
                int frames = FramesToHandOver(waiting, pump.FramesReady);
                while (frames > 0)
                {
                    pump.Fill(block, frames);
                    if (!SDL.PutAudioStreamData(_stream, MemoryMarshal.AsBytes(block.AsSpan()), frames * FrameBytes)) break;
                    waiting += frames;
                    played = true;
                    frames = FramesToHandOver(waiting, pump.FramesReady);
                }

                pump.SetDeviceBacklog(Math.Max(0, waiting - FramesAtLeast));
                Thread.Sleep(LookEveryMs);
            }
        }
    }
}
