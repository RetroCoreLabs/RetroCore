//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// An oscilloscope over one sound chip: captures the chip's newest samples from the mixer,
    /// finds a trigger so a steady tone stands still, reduces the window to a fixed number of
    /// display points, and measures peak and RMS. Shared by every host that draws a waveform; the
    /// host only turns <see cref="Points"/> into a line.
    /// </summary>
    /// <remarks>
    /// <para>The trigger is a rising zero crossing in the first half of the capture, the classic
    /// scope "auto" trigger. Without it the trace of a tone scrolls with every refresh and shows
    /// nothing but motion.</para>
    /// <para>Call <see cref="Capture"/> on the viewer's timer. It allocates nothing after
    /// construction.</para>
    /// </remarks>
    public sealed class WaveformScope
    {
        /// <summary>Display points a mixer card draws comfortably.</summary>
        public const int DefaultDisplayPoints = 256;

        /// <summary>Samples captured per refresh: about 46 ms at 44.1 kHz, enough for a couple of cycles of a bass note.</summary>
        public const int DefaultCaptureSamples = 2048;

        /// <summary>Below this peak the chip counts as silent and the trace is drawn dimmed.</summary>
        private const float SilenceThreshold = 0.0005f;

        private readonly SoundMixer _mixer;
        private readonly ISoundChip _chip;
        private readonly float[] _samples;
        private readonly float[] _points;

        /// <summary>Build a scope over a chip.</summary>
        /// <param name="mixer">The mixer the chip pushes into.</param>
        /// <param name="chip">The chip to watch.</param>
        /// <param name="displayPoints">Points per trace; at least 2.</param>
        /// <param name="captureSamples">Samples captured per refresh; at least <paramref name="displayPoints"/>.</param>
        public WaveformScope(SoundMixer mixer, ISoundChip chip, int displayPoints = DefaultDisplayPoints, int captureSamples = DefaultCaptureSamples)
        {
            _mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
            _chip = chip ?? throw new ArgumentNullException(nameof(chip));
            if (displayPoints < 2) displayPoints = 2;
            if (captureSamples < displayPoints) captureSamples = displayPoints;
            _samples = new float[captureSamples];
            _points = new float[displayPoints];
        }

        /// <summary>The chip being watched.</summary>
        public ISoundChip Chip
        {
            get { return _chip; }
        }

        /// <summary>The trace, -1..1, left to right. Valid after <see cref="Capture"/>.</summary>
        public ReadOnlySpan<float> Points
        {
            get { return _points; }
        }

        /// <summary>Largest absolute sample in the last capture.</summary>
        public float Peak { get; private set; }

        /// <summary>Root mean square of the last capture.</summary>
        public float Rms { get; private set; }

        /// <summary>True when the last capture had no signal worth drawing.</summary>
        public bool IsSilent { get; private set; } = true;

        /// <summary>Samples the last capture got from the mixer.</summary>
        public int CapturedSamples { get; private set; }

        /// <summary>Index in the capture the trace starts at: the trigger, or 0 when none was found.</summary>
        public int TriggerIndex { get; private set; }

        /// <summary>
        /// Capture the chip's newest samples and rebuild <see cref="Points"/>, <see cref="Peak"/>
        /// and <see cref="Rms"/>.
        /// </summary>
        /// <returns>False when the mixer had no samples for the chip; the trace is then flat.</returns>
        public bool Capture()
        {
            int n = _mixer.PeekRecentSamples(_chip, _samples);
            CapturedSamples = n;
            if (n < 2)
            {
                Array.Clear(_points, 0, _points.Length);
                Peak = 0;
                Rms = 0;
                IsSilent = true;
                TriggerIndex = 0;
                return false;
            }

            float peak = 0;
            double sumSquares = 0;
            for (int i = 0; i < n; i++)
            {
                float s = _samples[i];
                float a = s < 0 ? -s : s;
                if (a > peak) peak = a;
                sumSquares += (double)s * s;
            }

            Peak = peak;
            Rms = (float)Math.Sqrt(sumSquares / n);
            IsSilent = peak < SilenceThreshold;

            TriggerIndex = FindRisingZeroCrossing(_samples, n);
            int remaining = n - TriggerIndex;
            if (remaining < 2)
            {
                TriggerIndex = 0;
                remaining = n;
            }

            // Pick one sample per display point across the window after the trigger. When the
            // window is shorter than the trace the points repeat samples; when longer they skip.
            int points = _points.Length;
            for (int p = 0; p < points; p++)
            {
                long index = TriggerIndex + (long)p * (remaining - 1) / (points - 1);
                _points[p] = _samples[(int)index];
            }

            return true;
        }

        /// <summary>
        /// The first index in the first half of the capture where the signal goes from below zero
        /// to zero or above, or 0 when the signal never crosses there.
        /// </summary>
        /// <param name="samples">The capture.</param>
        /// <param name="count">Samples in it.</param>
        /// <returns>The trigger index.</returns>
        private static int FindRisingZeroCrossing(float[] samples, int count)
        {
            int half = count / 2;
            for (int i = 1; i < half; i++)
            {
                if (samples[i - 1] < 0f && samples[i] >= 0f) return i;
            }

            return 0;
        }
    }
}
