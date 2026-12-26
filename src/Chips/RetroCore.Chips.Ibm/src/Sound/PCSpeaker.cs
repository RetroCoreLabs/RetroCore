//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Ibm.Sound
{
    /// <summary>
    /// IBM PC / XT 1-bit speaker.
    /// </summary>
    /// <remarks>
    /// The speaker is driven by two inputs combined in motherboard logic:
    ///  - the Intel 8253 PIT counter-2 square-wave output (a tone generator).
    ///  - Port-61h bit 0 (counter-2 GATE enable) and bit 1 (direct speaker data).
    /// The output is <c>(GATE and PIT_out) or SpeakerData</c>.
    ///
    /// This chip has no I/O ports of its own — the machine routes Port-61h writes
    /// here via <see cref="SetControlBits"/> and the PIT counter-2 output via
    /// <see cref="SetSquareWaveInput"/>. <see cref="Clock(in SchedulerTick)"/> is
    /// ticked at the CPU clock rate and downsamples the 1-bit speaker state to the
    /// mixer's audio sample rate, applying a moving-average DC-offset filter so the
    /// unipolar speaker signal becomes a bipolar audio waveform centred on zero.
    ///
    /// <para>Between audio samples a clock only adds the cone level to the sample's sum, so
    /// the speaker sleeps through those clocks (<see cref="ClocksUntilWork"/>) and takes them
    /// all at once on the clock that ends the sample, the same clock it would push the sample
    /// on if clocked every time. A change of the cone level wakes it first, so the clocks
    /// before the change are counted at the old level and the ones after at the new.</para>
    /// </remarks>
    [Chip(0,
        Name = "PC Speaker",
        Description = "IBM PC 1-bit speaker — Port-61h + PIT counter-2 driven tone / PWM audio with DC-offset filtering",
        Manufacturer = "IBM",
        PartNumber = "PC-Speaker",
        Year = 1981,
        Channels = 1,
        HasNoiseGenerator = false,
        HasEnvelopeGenerator = false)]
    public sealed class PCSpeaker : ChipBase, ISoundChip, IWakeableDevice
    {
        /// <summary>Fixed-point scale applied to the CPU-tick counter so downsampling from MHz to kHz stays accurate without floating point.</summary>
        private const int FixedPointScaleFactor = 16;

        /// <summary>DC-blocking high-pass corner (Hz). ~14 Hz AC-couples the unipolar speaker signal without touching the audible tone — same value the SN76489 uses.</summary>
        private const double DcCutoffHz = 13.7;

        private int _cpuFrequencyHz;        // CPU clock the chip is ticked at
        private int _sampleRate;            // mixer output sample rate
        private int _speakerState;          // 1 = speaker pushed out, 0 = at rest
        private int _cpuTicksPerSample;     // fixed-point (×16) CPU ticks per audio sample
        private int _ticksUntilNextSample;  // fixed-point countdown to the next sample
        private float _magnitude;           // volume amplitude (typically 0.25)
        private float _currentSample;       // last DC-adjusted sample

        // First-order DC-blocking high-pass (y[n] = x[n] - x[n-1] + R*y[n-1]). This replaces
        // the old 512-tap moving average, whose comb response (notches every fs/512 Hz) and
        // slow settling coloured / muddied a short POST beep. This one-pole blocker passes the
        // tone cleanly and only strips the DC bias — matching the SN76489's DC path so the PC
        // speaker sounds as crisp as the BBC's PSG through the same mixer.
        private double _dcPole = 0.99804;
        private float _dcX1;
        private float _dcY1;

        // Area-under-curve integration of the 1-bit level across each output-sample window.
        // Instead of point-sampling the instantaneous level at the sample boundary (which
        // aliases when a square-wave edge falls between samples → buzz/noise), we average the
        // level over every CPU tick in the window. _levelHighTicks counts ticks the cone was
        // driven out; _windowTicks is the tick count of the window.
        private long _levelHighTicks;
        private long _windowTicks;

        // PIT counter-2 square-wave level (the OUT pin). Idles HIGH: on real silicon a
        // mode-2/3 counter that is not actively driving holds OUT high, and a disabled /
        // un-programmed counter-2 also reads high. Starting high is what lets a "direct
        // PWM" beep (software toggling only Port-61h bit 1 with the timer gate off) reach
        // the cone through the AND in UpdateSpeakerState.
        private bool _pitOutput = true;
        private bool _speakerData;          // Port-61h bit 1 (SPKR speaker-data enable)

        // The scheduler's wake while the speaker sleeps (see ClocksUntilWork); null when it is
        // clocked by hand.
        private DeviceWake? _wake;

        /// <summary>Construct the PC speaker. Call <see cref="Initialize"/> before clocking so the sample period is known.</summary>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public PCSpeaker(string name = "PC Speaker")
        {
            Name = name;
        }

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>Current 1-bit speaker output level — true when the cone is driven out. Exposed for tests and diagnostics.</summary>
        public bool SpeakerOutput => _speakerState != 0;

        /// <summary>The mixer output sample rate the speaker is currently generating for.</summary>
        public int SampleRate => _sampleRate;

        /// <summary>
        /// Configure the sample-rate conversion. Must be called once during machine
        /// setup before the speaker is clocked.
        /// </summary>
        /// <param name="cpuFrequencyHz">CPU clock the <see cref="Clock(in SchedulerTick)"/> is ticked at (e.g. 4_772_727 for the IBM PC).</param>
        /// <param name="audioSampleRate">Mixer output sample rate (typically 44100).</param>
        /// <param name="magnitude">Volume amplitude in the range 0.0 .. 1.0 (0.25 recommended).</param>
        public void Initialize(int cpuFrequencyHz, int audioSampleRate, float magnitude)
        {
            _wake?.Invoke();   // the sample period changes: count the clocks so far first
            ClearAudio();
            _cpuFrequencyHz = cpuFrequencyHz;
            _sampleRate = audioSampleRate;
            _cpuTicksPerSample = (cpuFrequencyHz * FixedPointScaleFactor) / audioSampleRate;
            _ticksUntilNextSample = _cpuTicksPerSample;
            _magnitude = magnitude;
            RecomputeDcPole();
        }

        /// <summary>
        /// Update the PIT counter-2 square-wave input. The machine wires the PIT
        /// counter-2 output-pin event to this method.
        /// </summary>
        /// <param name="level">Square-wave level — true = high, false = low.</param>
        public void SetSquareWaveInput(bool level)
        {
            // A change of the cone level: the clocks so far are counted at the old level.
            if ((_speakerData && level ? 1 : 0) != _speakerState)
                _wake?.Invoke();
            _pitOutput = level;
            UpdateSpeakerState();
        }

        /// <summary>
        /// Apply a Port-61h write. Only bit 1 (SPKR, the speaker-data enable) affects the
        /// cone: it gates counter-2's OUT through to the speaker (<c>speaker = OUT and SPKR</c>).
        /// Bit 0 (TIM2GATESPK) is the COUNTER-2 gate — it belongs to the PIT, not the
        /// speaker, and the machine routes it to the PIT's <c>SetGate(2)</c> separately,
        /// so it is intentionally ignored here. Modelling bit 0 as a second speaker gate
        /// (or, worse, ORing bit 1 in) is wrong: the classic BIOS beep does <c>OR AL,3</c>
        /// (bits 0 AND 1), and an OR would then force the cone permanently high and mask the
        /// tone — the "static then silence" bug this AND fixes.
        /// </summary>
        /// <param name="port61hValue">The byte written to Port-61h.</param>
        public void SetControlBits(byte port61hValue)
        {
            bool newData = (port61hValue & 0x02) != 0;
            if (newData != _speakerData)
            {
                // A change of the cone level: the clocks so far are counted at the old level.
                if ((newData && _pitOutput ? 1 : 0) != _speakerState)
                    _wake?.Invoke();
                _speakerData = newData;
                UpdateSpeakerState();
            }
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _wake?.Invoke();   // the sample period changes: count the clocks so far first
            _sampleRate = hz;
            if (_cpuFrequencyHz > 0 && hz > 0)
            {
                _cpuTicksPerSample = (_cpuFrequencyHz * FixedPointScaleFactor) / hz;
                _ticksUntilNextSample = _cpuTicksPerSample;
            }
            RecomputeDcPole();
        }

        /// <inheritdoc/>
        /// <remarks>The PC speaker pushes samples to the mixer from <see cref="Clock(in SchedulerTick)"/>, so the pull-based render is unused and returns 0.</remarks>
        public int Render(float[] buffer, int offset, int length) => 0;

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>
        /// Advance the speaker by one CPU tick — accumulate toward the next audio
        /// sample and, when due, DC-adjust the current speaker level and push it to
        /// the mixer. Registered with the scheduler at the CPU clock rate.
        /// </summary>
        /// <remarks>
        /// After a sleep the call stands for every clock slept through as well
        /// (<see cref="SchedulerTick.Clocks"/>). The cone level did not change during them (a
        /// change wakes the speaker) and none of them ended a sample
        /// (<see cref="ClocksUntilWork"/>), so they add the level and count down together, and
        /// the sample is pushed on the last one, as it would have been clocked one at a time.
        /// </remarks>
        /// <param name="tick">
        /// Scheduler timing context: the number of clocks it stands for (a default tick is one).
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!SoundState.Enabled || SoundState.Muted)
            {
                return;
            }

            long clocks = tick.Clocks < 1 ? 1 : tick.Clocks;

            // Integrate the 1-bit level over these CPU ticks (area-under-curve).
            _levelHighTicks += _speakerState * clocks;   // _speakerState is 0 or 1
            _windowTicks += clocks;

            _ticksUntilNextSample -= FixedPointScaleFactor * (int)clocks;
            if (_ticksUntilNextSample > 0)
            {
                return;
            }

            _ticksUntilNextSample += _cpuTicksPerSample;

            // The output sample is the TIME-WEIGHTED AVERAGE level over the window (its duty
            // cycle), not a point sample — this band-limits square-wave edges that fall
            // between output samples and removes the alias buzz. Then centre it around zero.
            float duty = _windowTicks > 0 ? (float)_levelHighTicks / _windowTicks : _speakerState;
            _levelHighTicks = 0;
            _windowTicks = 0;
            float unipolar = duty * _magnitude;
            _currentSample = ApplyDcAdjustment(unipolar);
            SoundState.Mixer?.PushSample(this, _currentSample);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many of the next clocks only add the cone level to the current sample.
        /// </summary>
        /// <remarks>
        /// <para>The countdown starts at the sample period times 16 and every clock takes 16 off it;
        /// the clock that takes the count to zero or below pushes the sample. The answer is
        /// the clocks before that one. Nothing else happens on a clock, and the only input, the
        /// cone level, wakes the speaker when it changes.</para>
        /// <para>While the speaker is switched off or muted a clock does nothing at all, so
        /// the countdown stands still and the same answer holds. The host may switch the sound
        /// back on during a sleep; the clocks of that sleep are then counted as switched on.
        /// When a switch made on the host thread reaches the emulated clocks is not fixed for a
        /// speaker clocked every time either.</para>
        /// <para>With no sample period set (before <see cref="Initialize"/>) the answer is 0.</para>
        /// </remarks>
        /// <returns>
        /// 0 when the next clock pushes a sample, else the number of clocks to skip.
        /// </returns>
        public long ClocksUntilWork()
        {
            // Clock n leaves _ticksUntilNextSample - 16n; the first n that reaches 0 or below
            // pushes the sample, and the n - 1 before it only count.
            int left = _ticksUntilNextSample;
            if (left <= FixedPointScaleFactor)
            {
                return 0;
            }
            return (left - 1) / FixedPointScaleFactor;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();   // the level and the sample restart: count the clocks so far first
            _pitOutput = true;      // OUT idles HIGH (see the field comment)
            _speakerData = false;
            ClearAudio();
            UpdateSpeakerState();
        }

        /// <summary>
        /// Recompute the 1-bit speaker output. The IBM PC/AT motherboard drives the cone
        /// from a single AND gate: <c>SPKR_out = counter-2_OUT and Port-61h.bit1</c>
        /// (see the IBM 5150/5170 schematic — 74LS74/AND of TIM2 and PB1). Port-61h bit 0
        /// only gates the COUNTER (handled by the PIT), so it does not appear here.
        /// </summary>
        private void UpdateSpeakerState()
        {
            bool on = _speakerData && _pitOutput;
            _speakerState = on ? 1 : 0;
        }

        /// <summary>
        /// AC-couple a unipolar sample: a first-order DC-blocking high-pass
        /// (<c>y[n] = x[n] - x[n-1] + R*y[n-1]</c>) strips the DC bias so the always-positive
        /// speaker signal becomes a bipolar waveform centred on zero, while passing the
        /// audible tone unchanged. R is set from the sample rate in <see cref="RecomputeDcPole"/>.
        /// </summary>
        /// <param name="inputSample">Unipolar sample (0.0 at rest, <c>magnitude</c> when driven).</param>
        /// <returns>The DC-blocked bipolar sample.</returns>
        private float ApplyDcAdjustment(float inputSample)
        {
            float y = inputSample - _dcX1 + (float)_dcPole * _dcY1;
            _dcX1 = inputSample;
            _dcY1 = y;
            return y;
        }

        /// <summary>Recompute the DC-blocker pole for the current sample rate.</summary>
        private void RecomputeDcPole()
        {
            if (_sampleRate > 0)
                _dcPole = System.Math.Exp(-2.0 * System.Math.PI * DcCutoffHz / _sampleRate);
        }

        /// <summary>Reset all audio-generation state to silence.</summary>
        private void ClearAudio()
        {
            _speakerState = 0;
            _cpuTicksPerSample = 0;
            _ticksUntilNextSample = 0;
            _magnitude = 0f;
            _currentSample = 0f;
            _dcX1 = 0f;
            _dcY1 = 0f;
            _levelHighTicks = 0;
            _windowTicks = 0;
        }
    }
}
