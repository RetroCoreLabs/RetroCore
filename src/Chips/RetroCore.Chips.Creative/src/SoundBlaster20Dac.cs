//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Creative
{
    /// <summary>
    /// The Sound Blaster's 8-bit DAC and the mute switch behind it, as one sound source for the
    /// host mixer.
    /// </summary>
    /// <remarks>
    /// <para><b>The board.</b> Port 1 of the 8051 drives the eight inputs of an MC1408 DAC (P1.0
    /// the least significant bit; Sb202Spec.md, pin table; SnarkBarker.pdf, "AUDIO DAC", U12 pins
    /// 5-12 on nets DAC7-DAC0). Its current is turned into a voltage, passes an anti-alias filter,
    /// and a transistor switched by P2.0 (MUTE_EN, high to mute) shorts it to ground
    /// (SnarkBarker.pdf, "MUTE CIRCUIT"; Sb202Spec.md, "MUTE_EN").</para>
    /// <para><b>This model.</b> The card calls <see cref="Advance"/> once every 8051 machine cycle
    /// (1 microsecond) with the levels on P1 and P2.0. The DAC is taken as linear: code 80h is
    /// silence and each step is 1/128 of full scale either way, so the sample is (code - 128) / 128.
    /// That puts the AC coupling of the analog stages at its settled value; the current-to-voltage
    /// stage, the anti-alias filter, the coupling and the volume knob are not modeled (Nuget/BUGS.md,
    /// "Sound Blaster 2.0, the analog side"). Muted, the output is 0. The mixer gets the average of
    /// the samples in each of its own sample periods.</para>
    /// </remarks>
    public sealed class SoundBlaster20Dac : ISoundChip
    {
        // ── Fields ──

        // The mixer's sample rate, and the sum and count of the 1 MHz samples in the mixer's
        // current sample period; the accumulator counts mixer periods in whole numbers.
        private int _mixerSampleRate;
        private long _resampleAccumulator;
        private long _resampleSum;
        private int _resampleCount;

        // ── Constants ──

        /// <summary>
        /// How often <see cref="Advance"/> is called: once an 8051 machine cycle, 12 MHz / 12.
        /// </summary>
        public const int UpdateHz = 1_000_000;

        // ── Properties ──

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// Gets the code the DAC was given at the last <see cref="Advance"/>.
        /// </summary>
        public byte LastCode { get; private set; } = 0x80;

        /// <summary>
        /// Gets whether the mute switch was on at the last <see cref="Advance"/>.
        /// </summary>
        public bool Muted { get; private set; } = true;

        /// <summary>
        /// Gets how many samples this DAC has handed to the mixer.
        /// </summary>
        public long SamplesPushed { get; private set; }

        /// <summary>
        /// Gets the largest distance from silence (code 80h) of any sample handed to the mixer,
        /// as a fraction of full scale; a test reads it to see that sound came out.
        /// </summary>
        public float PeakPushed { get; private set; }

        // ── Public methods ──

        /// <summary>
        /// One machine cycle of the 8051: the DAC holds <paramref name="code"/> for 1 microsecond.
        /// </summary>
        /// <param name="code">
        /// The levels on P1.
        /// </param>
        /// <param name="muted">
        /// True while P2.0 (MUTE_EN) is high.
        /// </param>
        public void Advance(byte code, bool muted)
        {
            LastCode = code;
            Muted = muted;
            ISoundMixer? mixer = SoundState.Mixer;
            if (mixer == null || _mixerSampleRate <= 0 || !SoundState.Enabled || SoundState.Muted)
            {
                return;
            }
            _resampleSum += muted ? 0 : code - 128;
            _resampleCount++;
            _resampleAccumulator += _mixerSampleRate;
            if (_resampleAccumulator < UpdateHz)
            {
                return;
            }
            _resampleAccumulator -= UpdateHz;
            float sample = (float)_resampleSum / _resampleCount / 128f;
            _resampleSum = 0;
            _resampleCount = 0;
            SamplesPushed++;
            float size = sample < 0 ? -sample : sample;
            if (size > PeakPushed)
            {
                PeakPushed = size;
            }
            mixer.PushSample(this, sample);
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _mixerSampleRate = hz;
            _resampleAccumulator = 0;
            _resampleSum = 0;
            _resampleCount = 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The DAC keeps no state of its own beyond what the 8051 drives; the mixer's partial
        /// period is dropped.
        /// </remarks>
        public void Reset()
        {
            _resampleAccumulator = 0;
            _resampleSum = 0;
            _resampleCount = 0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The DAC pushes its samples from <see cref="Advance"/>, so this pull-based render is not
        /// used and returns 0.
        /// </remarks>
        public int Render(float[] buffer, int offset, int length)
        {
            return 0;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            SoundState.RegisterWithSoundMixer(mixer);
            SetSampleRate(mixer.SampleRate);
        }
    }
}
