//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Apple II speaker — a single-bit audio device driven by every access
    /// to soft switch <c>$C030</c>. The real silicon toggles the speaker
    /// cone position on each read or write of that address; Applesoft's
    /// <c>BELL</c> routine at <c>$FBDD</c> drives it ~500 times over ~100 ms
    /// to produce a ~1 kHz tone (CTRL-G or <c>PRINT CHR$(7)</c>).
    ///
    /// <para>A sound sample is the mean position of the cone since the sample before it, so a pulse that is
    /// shorter than a sample is heard as loud as it is long. The speaker hangs on a capacitor (Apple IIe
    /// Technical Reference Manual, page 189: the signal is "AC coupled"), so a cone that stays where it is
    /// goes silent.</para>
    /// </summary>
    // A speaker on a one-bit switch, not a chip: no maker, part number or year is stated.
    // "The speaker is connected to a soft switch that toggles ... it changes from one to the other each time it is accessed",
    // at $C030: Apple IIe Technical Reference Manual, pages 37 and 38.
    [Chip(0,
        Name = "Speaker",
        Description = "The built-in speaker: every access to $C030 moves the cone to its other position.",
        Channels = 1)]
    public sealed class AppleIISpeaker : IChip, ISoundChip, ISchedulableDevice
    {
        /// <summary>Peak amplitude of the square wave. Kept modest so mixing with future chips doesn't clip.</summary>
        public const float Amplitude = 0.35f;

        private readonly SoundChipState _state = new SoundChipState();
        private int _sampleRate = 44100;
        private bool _cone;   // false = -Amplitude, true = +Amplitude.
        private long _clickCount;

        // What the capacitor leaves of a steady level from one sample to the next: 1/2000 less, so half of it
        // is gone after 31 ms at 44.1 kHz. The value of the capacitor is not in the manual.
        private const float Decay = 0.9995f;

        private System.Func<long>? _cpuCycles;
        private long _sampleStart;           // the cycle of the last sample
        private long _levelStart;            // the cycle from which _levelTime has not been counted
        private double _levelTime;           // the position of the cone times cycles, since the last sample
        private float _lastMean = -Amplitude;
        private float _output;

        /// <summary>True while the speaker cone is in the "up" position — visible for tests / diagnostics.</summary>
        public bool ConeUp => _cone;

        /// <summary>Total number of <see cref="Click"/> calls since construction — diagnostic only (not cleared on Reset so tests can compare before/after).</summary>
        public long ClickCount => _clickCount;

        // ── IChip ────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name => "AppleIISpeaker";

        /// <inheritdoc/>
        public string ChipType => "Speaker";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public void Reset()
        {
            _cone = false;
            _levelTime = 0;
            _sampleStart = _levelStart = Now();
            _lastMean = -Amplitude;
            _output = 0f;
        }

        // ── ISoundChip ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public SoundChipState SoundState => _state;

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _sampleRate = hz;   // SoundChipState.SampleRate is assembly-internal; keep a local copy.
        }

        /// <summary>Current sample rate the mixer is driving us at (Hz).</summary>
        public int SampleRate => _sampleRate;

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            // Pull fallback — the push path (<see cref="EmitSample"/>) is the
            // normal one; this goes on with the last sample if the mixer pulls
            // without enough pushed samples.
            float v = _output;
            for (int i = 0; i < length; i++)
            {
                buffer[offset + i * 2] = v;
                buffer[offset + i * 2 + 1] = v;
            }
            return length;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _state.RegisterWithSoundMixer(mixer);
        }

        // ── ISchedulableDevice ───────────────────────────────────────────────

        /// <summary>Makes one sound sample. The scheduler calls it at the sample rate.</summary>
        /// <param name="tick">The scheduler's tick; not used.</param>
        public void Clock(in SchedulerTick tick) => EmitSample();

        // ── Speaker-specific API ─────────────────────────────────────────────

        /// <summary>Toggle the cone. Invoked once per CPU access to <c>$C030</c> (read or write — the real silicon doesn't distinguish).</summary>
        public void Click()
        {
            CountLevel(Now());
            _cone = !_cone;
            _clickCount++;
        }

        /// <summary>Sets where the speaker reads the time from. Without it every sample takes the cone as it is.</summary>
        /// <param name="cycles">Gives the time in CPU cycles.</param>
        public void SetCpuCycleSource(System.Func<long> cycles)
        {
            _cpuCycles = cycles;
            _sampleStart = _levelStart = cycles();
        }

        private long Now() => _cpuCycles != null ? _cpuCycles() : 0;

        private float Level => _cone ? Amplitude : -Amplitude;

        // Adds the time the cone has stood where it is.
        private void CountLevel(long now)
        {
            _levelTime += (double)Level * (now - _levelStart);
            _levelStart = now;
        }

        /// <summary>
        /// Gives the mixer one sample: the mean position of the cone since the last one, behind the capacitor.
        /// </summary>
        public void EmitSample()
        {
            long now = Now();
            CountLevel(now);
            float mean = now > _sampleStart ? (float)(_levelTime / (now - _sampleStart)) : Level;
            _sampleStart = now;
            _levelTime = 0;

            _output = (_output * Decay) + (mean - _lastMean);
            _lastMean = mean;
            if (System.Math.Abs(_output) < 0.0005f) _output = 0f;

            if (!IsEnabled || _state.Muted) return;
            _state.Mixer?.PushSample(this, _output);
        }
    }
}
