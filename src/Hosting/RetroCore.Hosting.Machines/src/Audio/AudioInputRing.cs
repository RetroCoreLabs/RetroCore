//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Hosting.Machines.Audio
{
    /// <summary>
    /// The recorded sound between a host recording device and a chip's sound input: the device's
    /// thread writes the blocks it captures, the machine's thread reads one sample at a time as
    /// the chip's own time goes on.
    /// </summary>
    /// <remarks>
    /// <para>One writer and one reader, no lock: each side moves only its own position, and the
    /// positions are read and written with <see cref="Volatile"/>.</para>
    /// <para>The machine and the host's sound card run from different clocks. When the reader
    /// finds nothing waiting it gets no sample (the chip keeps its last level). When the writer
    /// finds the ring full, the samples that do not fit are dropped and counted in
    /// <see cref="Dropped"/>; the ring holds a quarter of a second, so that happens only when the
    /// machine is paused or runs far slower than its real speed.</para>
    /// </remarks>
    public sealed class AudioInputRing : IAudioInputSource
    {
        // ── Fields ──

        private readonly float[] _samples;
        private readonly int _sampleRate;

        // Positions counted from the start, never wrapped (a long holds centuries of samples).
        private long _written;
        private long _read;
        private long _dropped;

        // ── Constructors ──

        /// <summary>
        /// Builds an empty ring for a device's rate, holding a quarter of a second.
        /// </summary>
        /// <param name="sampleRate">
        /// The rate the device records at, in Hz.
        /// </param>
        public AudioInputRing(int sampleRate)
        {
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate), "The sample rate must be above 0.");
            _sampleRate = sampleRate;
            _samples = new float[Math.Max(16, sampleRate / 4)];
        }

        // ── Properties ──

        /// <inheritdoc/>
        public int SampleRate => _sampleRate;

        /// <summary>
        /// Gets how many captured samples did not fit and were dropped.
        /// </summary>
        public long Dropped => Volatile.Read(ref _dropped);

        /// <summary>
        /// Gets how many samples are waiting to be read.
        /// </summary>
        public int Waiting => (int)(Volatile.Read(ref _written) - Volatile.Read(ref _read));

        // ── Public methods ──

        /// <summary>
        /// Adds a captured block (the device's thread). Matches <c>AudioCaptureCallback</c>.
        /// </summary>
        /// <param name="mono">
        /// The samples.
        /// </param>
        /// <param name="count">
        /// How many of them are new.
        /// </param>
        public void Write(float[] mono, int count)
        {
            long written = _written;
            long free = _samples.Length - (written - Volatile.Read(ref _read));
            int take = count;
            if (take > free)
            {
                take = (int)free;
                Volatile.Write(ref _dropped, _dropped + (count - take));
            }
            for (int i = 0; i < take; i++)
            {
                _samples[(int)((written + i) % _samples.Length)] = mono[i];
            }
            Volatile.Write(ref _written, written + take);
        }

        /// <inheritdoc/>
        public bool TryRead(out float sample)
        {
            long read = _read;
            if (read >= Volatile.Read(ref _written))
            {
                sample = 0f;
                return false;
            }
            sample = _samples[(int)(read % _samples.Length)];
            Volatile.Write(ref _read, read + 1);
            return true;
        }
    }
}
