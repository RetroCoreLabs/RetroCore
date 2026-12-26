//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

// NOTE (port history): this is the user's original C# Beeper
// (Emulated.HW/Common/Sound/Beeper.cs) lifted into the NuGet ecosystem.
// The DSP — 16x fixed-point downsampling + 512-tap DC-removal filter — is
// preserved verbatim. ONLY the plumbing changed: legacy IOMemoryBase /
// InterruptInfo / legacy SoundMixer became ChipBase + ISoundChip + the
// push-per-chip ISoundMixer. The C header Chips/Beeper.c was deliberately
// NOT used as a source.

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// Simple square-wave beeper for 1-bit sound systems.
    /// </summary>
    /// <remarks>
    /// Used by: ZX Spectrum, Apple II, and other simple 1-bit speaker systems.
    ///
    /// How it works:
    ///  - Converts CPU-rate state changes (speaker ON/OFF at ~MHz) to audio samples (~44 kHz).
    ///  - Uses fixed-point arithmetic (16x scale) for precision when downsampling.
    ///  - Applies DC offset removal to centre the waveform (prevents speaker damage / distortion).
    ///  - Generates bipolar audio samples from a unipolar speaker state:
    ///     * Unipolar input: speaker state 0/1 scaled to 0.0/0.25 (always positive).
    ///     * Bipolar output: DC-adjusted to -0.125/+0.125 (centred around zero).
    ///     * Why: speakers need signals that oscillate above/below zero to push the cone forward/backward.
    ///     * A DC offset (always-positive signal) would damage speakers by holding the cone to one side.
    ///
    /// Integration with the machine Run loop:
    ///  - <see cref="Tick"/> MUST be called at the CPU frequency (e.g. 3.5 MHz for ZX Spectrum) —
    ///    one call per emulated T-state. The beeper counts down internally and pushes one audio
    ///    sample into its <see cref="ISoundMixer"/> every <c>cpuFrequency / sampleRate</c> ticks.
    ///  - <see cref="SetSound"/> is called when the emulated machine writes the speaker bit
    ///    (port $FE bit 4 on the Spectrum); the ULA drives this via its beeper-bits event.
    /// </remarks>
    [Chip(0,
        Name = "Beeper",
        Description = "1-bit speaker — square-wave tone driven by port $FE bit 4, with DC-removal filter",
        Manufacturer = "Sinclair Research",
        PartNumber = "1-bit speaker",
        Year = 1982,
        Channels = 1,
        HasNoiseGenerator = false,
        HasEnvelopeGenerator = false)]
    public sealed class Beeper : ChipBase, ISoundChip
    {
        /// <summary>
        /// Fixed-point precision multiplier for accurate tick counting.
        /// Multiplies CPU ticks by 16 to avoid rounding errors when downsampling from MHz to kHz.
        /// </summary>
        private const int FIXED_POINT_SCALE_FACTOR = 16;

        /// <summary>
        /// DC offset filter buffer size (number of samples in moving average window).
        /// Larger buffer = smoother filtering but slower response to signal changes.
        /// Must be a power of two so the circular-buffer wrap is a bit mask.
        /// </summary>
        private const int DC_FILTER_BUFFER_SIZE = 512;

        /// <summary>
        /// Object to keep the beeper's internal state.
        /// </summary>
        private sealed class BeeperState
        {
            /// <summary>Speaker state: 1 = ON, 0 = OFF.</summary>
            public int SpeakerState { get; set; }

            /// <summary>CPU ticks per audio sample (fixed-point scaled by 16x for precision).</summary>
            public int CpuTicksPerSample { get; set; }

            /// <summary>Countdown of CPU ticks until next audio sample is generated.</summary>
            public int TicksUntilNextSample { get; set; }

            /// <summary>Volume magnitude (typically 0.25).</summary>
            public float Magnitude { get; set; }

            /// <summary>Current audio sample value after DC adjustment.</summary>
            public float CurrentSample { get; set; }

            /// <summary>Running sum for DC adjustment filter.</summary>
            public float DcAdjustmentSum { get; set; }

            /// <summary>Current position in DC adjustment circular buffer.</summary>
            public uint DcBufferPosition { get; set; }

            /// <summary>Circular buffer for DC adjustment (removes DC offset from signal).</summary>
            public float[] DcAdjustmentBuffer { get; set; } = new float[DC_FILTER_BUFFER_SIZE];

            public BeeperState()
            {
                Clear();
            }

            public void Clear()
            {
                SpeakerState = 0;
                CpuTicksPerSample = 0;
                TicksUntilNextSample = 0;
                Magnitude = 0f;
                CurrentSample = 0f;
                DcAdjustmentSum = 0f;
                DcBufferPosition = 0;
                DcAdjustmentBuffer = new float[DC_FILTER_BUFFER_SIZE];
            }
        }

        private readonly BeeperState _state;
        private ISoundMixer? _soundMixer;

        // Cached so SetSampleRate (called by SoundMixer.AddChip after Initialize)
        // can recompute CpuTicksPerSample against the original CPU frequency.
        // SoundChipState.SampleRate is internal-set (Abstractions-only), so the
        // chip keeps its own copy of the audio rate.
        private int _cpuFrequencyHz;
        private int _sampleRateHz = 44100;
        private float _magnitude = 0.25f;

        /// <summary>Construct the beeper. <paramref name="name"/> is the diagnostic instance label.</summary>
        public Beeper(string name = "Beeper")
        {
            Name = name;
            _state = new BeeperState();
        }

        /// <summary>ISoundChip runtime state (volume / pan / mute / mixer binding).</summary>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// Initialize the beeper with machine parameters. Calculates how many CPU
        /// ticks must pass before generating each audio sample, using fixed-point
        /// arithmetic (16x scale) for precision when downsampling from CPU rate to
        /// audio rate.
        /// </summary>
        /// <param name="cpuFrequencyHz">CPU clock frequency in Hz (e.g. 3500000 for ZX Spectrum).</param>
        /// <param name="audioSampleRate">Audio sample rate in Hz (typically 44100).</param>
        /// <param name="magnitude">Volume level (0.25 is the conventional 1-bit-speaker level).</param>
        public void Initialize(int cpuFrequencyHz, int audioSampleRate, float magnitude)
        {
            _cpuFrequencyHz = cpuFrequencyHz;
            _magnitude = magnitude;
            _sampleRateHz = audioSampleRate;
            RecomputeSamplePeriod();
        }

        /// <summary>
        /// Set the beeper state ON or OFF. Typically called when the emulated
        /// system writes to the speaker I/O port (Spectrum: port $FE bit 4).
        /// </summary>
        /// <param name="soundOn">true = speaker ON (1), false = speaker OFF (0).</param>
        public void SetSound(bool soundOn)
        {
            _state.SpeakerState = soundOn ? 1 : 0;
        }

        // ── ISoundChip ──────────────────────────────────────────────────────

        /// <summary>The mixer sets the chip's sample rate to match its own; recompute the sample period.</summary>
        public void SetSampleRate(int hz)
        {
            _sampleRateHz = hz;
            RecomputeSamplePeriod();
        }

        /// <summary>Register with a mixer so the chip can push samples directly during its tick.</summary>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _soundMixer = mixer;
            SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>
        /// Pull-based rendering is unused — the beeper is push-based: <see cref="Tick"/>
        /// pushes samples into the mixer. Always returns 0 frames.
        /// </summary>
        public int Render(float[] buffer, int offset, int length) => 0;

        // ── ChipBase ────────────────────────────────────────────────────────

        /// <summary>
        /// Reset the beeper: silence the speaker and clear the DC-removal filter so a
        /// machine reset cannot leave a stuck tone or a biased filter window.
        /// </summary>
        public override void Reset()
        {
            _state.Clear();
            RecomputeSamplePeriod();
        }

        /// <summary>
        /// Tick the beeper one CPU clock cycle. MUST be called at the CPU frequency
        /// (e.g. 3.5 MHz for ZX Spectrum). Generates audio samples at the configured
        /// sample rate by counting down CPU ticks, then pushes each finished sample
        /// into the registered mixer.
        /// </summary>
        public override void Tick()
        {
            // Count down CPU ticks (using fixed-point arithmetic for precision).
            _state.TicksUntilNextSample -= FIXED_POINT_SCALE_FACTOR;

            // Time to generate a new audio sample?
            if (_state.TicksUntilNextSample <= 0)
            {
                // Reset counter for next sample.
                _state.TicksUntilNextSample += _state.CpuTicksPerSample;

                // Generate sample: convert speaker state (0/1) to volume, then apply DC adjustment.
                // Step 1: SpeakerState (0 or 1) * Magnitude (0.25) = unipolar signal (0.0 or 0.25).
                float unipolarSample = _state.SpeakerState * _state.Magnitude;

                // Step 2: DC adjustment converts to bipolar signal (-0.125 to +0.125).
                _state.CurrentSample = ApplyDcAdjustment(unipolarSample);

                // Direct push to the mixer when a sample is ready.
                _soundMixer?.PushSample(this, _state.CurrentSample);
            }
        }

        /// <summary>Most recent DC-adjusted sample — exposed for unit tests.</summary>
        public float CurrentSample => _state.CurrentSample;

        // ── Private helpers ─────────────────────────────────────────────────

        private void RecomputeSamplePeriod()
        {
            int sampleRate = _sampleRateHz;
            if (_cpuFrequencyHz > 0 && sampleRate > 0)
            {
                // CPU ticks per audio sample with 16x precision boost.
                _state.CpuTicksPerSample = (_cpuFrequencyHz * FIXED_POINT_SCALE_FACTOR) / sampleRate;
                _state.TicksUntilNextSample = _state.CpuTicksPerSample;
            }
            _state.Magnitude = _magnitude;
        }

        /// <summary>
        /// DC adjustment filter (from StSound) — removes DC offset to centre the signal
        /// around zero. Converts a unipolar signal (always positive: 0.0 or 0.25) to a
        /// bipolar audio sample (centred around zero: -0.125 to +0.125).
        ///
        /// Uses a 512-sample moving-average filter to calculate the DC offset (average
        /// value), then subtracts it from each sample to centre the waveform. This is
        /// critical because a unipolar signal keeps the speaker cone pushed to one side
        /// (can damage the speaker), while a bipolar signal makes the cone oscillate
        /// forward/backward for proper sound generation, and audio equipment expects
        /// signals centred at zero.
        /// </summary>
        /// <param name="inputSample">Raw unipolar input sample (0.0 when OFF, magnitude when ON).</param>
        /// <returns>DC-adjusted bipolar sample centred around zero.</returns>
        private float ApplyDcAdjustment(float inputSample)
        {
            // Remove oldest sample from running sum.
            _state.DcAdjustmentSum -= _state.DcAdjustmentBuffer[_state.DcBufferPosition];
            // Add new sample to running sum.
            _state.DcAdjustmentSum += inputSample;
            // Store new sample in circular buffer.
            _state.DcAdjustmentBuffer[_state.DcBufferPosition] = inputSample;
            // Advance position in circular buffer (wraps around using bit mask).
            _state.DcBufferPosition = (_state.DcBufferPosition + 1) & (DC_FILTER_BUFFER_SIZE - 1);
            // Return centred sample (input minus average).
            return inputSample - (_state.DcAdjustmentSum / DC_FILTER_BUFFER_SIZE);
        }
    }
}
