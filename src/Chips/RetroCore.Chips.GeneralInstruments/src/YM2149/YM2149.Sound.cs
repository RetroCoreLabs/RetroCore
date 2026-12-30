//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.GeneralInstruments.YM2149
{
    /// <summary>
    /// YM2149 / AY-3-8910 sound synthesis — the <see cref="ISoundChip"/> half of
    /// the PSG. Renders the 3 square-wave tone channels, the noise generator and
    /// the hardware envelope from the chip's live register state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Timing model.</b> The PSG's internal generators are clocked at
    /// <c>masterClock / 8</c> (250 kHz for the Atari ST's 2 MHz YM2149). A tone
    /// channel's square output toggles every <c>TP</c> internal ticks (TP = the
    /// 12-bit tone period), giving the datasheet tone frequency
    /// <c>f = clock / (16 * TP)</c>. The noise LFSR shifts every <c>2 * NP</c> ticks
    /// (<c>clock / (16 * NP)</c>) and the envelope advances one of its 32 levels
    /// every <c>32 * EP</c> ticks (<c>clock / (256 * EP)</c>). <see cref="Render"/>
    /// is pull-driven by the host audio callback: for each output frame it advances
    /// the generators by the (fractional) number of internal ticks per output sample
    /// and box-averages the gated output to reduce aliasing.
    /// </para>
    /// <para>
    /// <b>Mixing.</b> Per channel the tone and noise bits are gated together (a
    /// disabled source is held high, per the AY mixer register R7), the result
    /// selects between 0 and the channel amplitude (fixed 4-bit volume or the shared
    /// 5-bit envelope level), and the three channels are summed. Volume / pan / mute
    /// from <see cref="SoundChipState"/> are applied by this chip; the
    /// <see cref="ISoundMixer"/> resamples and mixes with any other chips.
    /// </para>
    /// </remarks>
    public partial class YM2149
    {
        // ── ISoundChip plumbing ─────────────────────────────────────────────
        private readonly SoundChipState _soundState = new SoundChipState
        {
            Volume = 1.0f,
            Pan = 0.0f,
        };

        // Master clock feeding the PSG. The Atari ST drives the YM2149 at 2 MHz
        // (the [Chip] nominal). Other hosts (Amstrad CPC 1 MHz, ZX Spectrum 128
        // ~1.7734 MHz) set this so the generator timing matches their board.
        private int _clockHz = 2_000_000;
        private int _sampleRate = 44100;

        // Render() path: number of internal (clock/8) generator ticks per output
        // sample, plus the running fractional remainder so no ticks are lost.
        private double _ticksPerSample = (2_000_000.0 / 8.0) / 44100.0;
        private double _tickAccum;

        // Live mixer path (Tick → PushSample). The scheduler ticks this chip at its
        // clock rate (PsgClockHz). Tick() steps the generators at clock/8 and pushes
        // one mono sample into the bound ISoundMixer every _tickSamplePeriod ticks —
        // the same model the sibling AY38910 uses (the SoundMixer reads the per-chip
        // ring buffer that PushSample fills; it does NOT call Render()).
        private int _clockDiv8;                // 0..7 divider for the clock/8 step
        private double _tickSampleAccum;       // tick position within the current output sample
        private double _tickSamplePeriod = 2_000_000.0 / 44100.0;
        private float _heldSample;             // current 250 kHz generator output (held between steps)
        private float _resampleAccum;          // running box-integral toward the current output sample

        // Subsonic DC-blocking high-pass on the live output (analog AC coupling). The
        // PSG square/level output is unipolar (0..level) and so carries a large DC
        // bias; the real ST AC-couples it away. First-order HPF
        // y[n] = x[n] - x[n-1] + pole*y[n-1], with the pole set for ~13.7 Hz at
        // 44.1 kHz (Hatari sound.c Subsonic_IIR_HPF, "Z pole = 0.99804"). Applied on
        // the Tick→PushSample path only; Render() stays the raw pre-filter tap.
        private const double DcCutoffHz = 13.7;
        private double _dcPole = 0.99804;
        private float _dcX1;                    // previous filter input
        private float _dcY1;                    // previous filter output

        // STF analog output low-pass (the C10/R8/R9/R10 RC network on the ST audio
        // out). It is ASYMMETRIC: the Q1 buffer's pull-up and pull-down present
        // different source resistances, so a rising edge sees fc ≈ 7.7 kHz and a
        // falling edge fc ≈ 2.1 kHz (Hatari sound.c LowPassFilter / STF schematic).
        // Coefficients are derived from those documented corner frequencies via the
        // bilinear transform, so they track the output sample rate. First-order:
        // y[n] = b*(x[n] + x[n-1]) + a*y[n-1], with 2b + a = 1 (unity DC gain).
        private const double LpfCutoffUpHz = 7693.7;     // YM pull-up corner
        private const double LpfCutoffDownHz = 2096.6;   // R8 pull-down corner
        private float _lpfAUp, _lpfBUp;
        private float _lpfADown, _lpfBDown;
        private float _lpfX1;                   // previous LPF input
        private float _lpfY1;                   // previous LPF output

        // ── Tone generators (3 channels) ────────────────────────────────────
        private readonly int[] _toneCounter = new int[3];
        private readonly int[] _toneOutput = new int[3];   // current square level 0/1

        // ── Noise generator ─────────────────────────────────────────────────
        private int _noiseCounter;
        private int _noisePrescale;        // /2 divider so the LFSR shifts at clock/(16×NP)
        private uint _noiseRng = 1;        // 17-bit LFSR (must never be all-zero)
        private int _noiseOutput;          // current noise level 0/1

        // ── Envelope generator ──────────────────────────────────────────────
        private int _envCounter;
        private int _envStep;              // 0..31 position within the current ramp
        private int _envVolume;            // 0..31 current envelope output level
        private bool _envHolding;          // ramp finished and held
        private bool _envCurAttack;        // current ramp direction (true = rising)
        private bool _envContinue;         // R13 bit 3
        private bool _envAttack0;          // R13 bit 2 (initial direction)
        private bool _envAlternate;        // R13 bit 1
        private bool _envHold;             // R13 bit 0

        // ════════════════════════════════════════════════════════════════════
        //  HOW THE VOLUME TABLES WERE CREATED
        // ════════════════════════════════════════════════════════════════════
        //
        // Everything below is GENERATED from first principles / documented chip
        // behaviour. No measured lookup table is copied in — the measured ST
        // volume tables (Paulo Simoes, shipped in Hatari's ym2149_fixed_vol.h) are
        // GPL / separately-copyrighted data and must NOT enter this MIT codebase.
        // Instead we reconstruct equivalent behaviour analytically and CALIBRATE a
        // single scalar against one published ratio. Three pieces:
        //
        // 1. VolTable[32] — the per-voice 5-bit DAC (see BuildVolumeTable).
        //    The YM2149's amplitude DAC is logarithmic: each of its 5-bit steps is
        //    ~1.5 dB, i.e. an output ratio of 10^(1.5/20) ≈ 1.189 per step. So
        //        VolTable[i] = MixHeadroom · 10^(-1.5·(31 - i)/20),  VolTable[0] = 0
        //    giving a geometric ladder from silence (index 0) up to MixHeadroom at
        //    index 31. This is not a guess: the measured single-voice table in
        //    Hatari (ymout1c5bit: …369, 438, 521, 619…) has consecutive ratios
        //    438/369 = 1.187, 521/438 = 1.189, 619/521 = 1.188 … — i.e. the real ST
        //    single-voice DAC IS 1.5 dB/step, so this generated curve reproduces the
        //    measured per-voice levels point-for-point WITHOUT copying them. The
        //    whole table is scaled by MixHeadroom (< 1) so one voice never reaches
        //    full scale, leaving room for the multi-voice sum (see point 3).
        //
        // 2. Vol4To5[16] — fixed 4-bit volume → 5-bit DAC index.
        //    A register-8/9/10 fixed volume is 4-bit; the envelope DAC is 5-bit. The
        //    documented mapping is volume5 = volume4·2 + 1, with the two lowest
        //    values pinned (0→0, 1→1) so [0,15] maps onto [0,31] with 0 silent and
        //    15 = full scale. That yields the constants below.
        //
        // 3. The 3-voice combination — NOT a table, a derived formula (ComputeSample).
        //    A real ST ties the three voice outputs to a common node with a pull-down
        //    to ground, so the combined output is the resistor-divider of the voice
        //    conductances, NOT a linear sum. Writing each voice's standalone divider
        //    ratio as d (= its single-voice level from VolTable), the pull-down
        //    conductance cancels and the node output is
        //        out = S / (S + 1),   S = Σ dₙ / (1 − dₙ).
        //    This is parameter-free and reproduces a single voice EXACTLY (out = d)
        //    while two/three voices compress sub-linearly. The ONE free scalar is
        //    MixHeadroom (the single-voice-max ratio): the model's 2-voice/1-voice
        //    ratio is 2/(1+MixHeadroom); the measured ST table gives
        //    55377/34469 = 1.607 (2-voice-max / 1-voice-max), so MixHeadroom =
        //    2/1.607 − 1 = 0.245. That is the only number taken from the measured
        //    data — a single published ratio, not the table.
        //
        // Validation lives in YM2149SoundTests (step ratios, 1/2/3-voice levels
        // 0.245 / 0.394 / 0.493, monotonicity, the 1.607 ratio).
        // ════════════════════════════════════════════════════════════════════

        // Per-voice 5-bit DAC: 1.5 dB/step log curve, index 0 = silence (see above).
        private static readonly float[] VolTable = BuildVolumeTable();

        // Fixed 4-bit volume → 5-bit DAC index: volume5 = volume4*2+1, except 0→0
        // and 1→1 (maps [0,15] onto [0,31]; Hatari sound.c YmVolume4to5).
        private static readonly int[] Vol4To5 =
            { 0, 1, 5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31 };

        /// <inheritdoc/>
        public SoundChipState SoundState => _soundState;

        /// <summary>
        /// Master clock fed to the PSG, in Hz. Defaults to the Atari ST's 2 MHz;
        /// other host boards set their own rate so the tone / noise / envelope
        /// timing is correct. Updating it recomputes the internal step rate.
        /// </summary>
        public int PsgClockHz
        {
            get => _clockHz;
            set
            {
                if (value > 0)
                {
                    _wake?.Invoke();
                    _clockHz = value;
                    RecomputeStepRate();
                }
            }
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0) return;
            _wake?.Invoke();
            _sampleRate = hz;
            RecomputeStepRate();
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _soundState.RegisterWithSoundMixer(mixer);
        }

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            bool silent = _soundState.Muted || !_soundState.Enabled;
            float vol = _soundState.Volume;
            float pan = _soundState.Pan;
            // Equal-power-ish linear pan: pan -1 → full left, +1 → full right.
            float leftGain = 1.0f - Math.Max(0.0f, pan);
            float rightGain = 1.0f + Math.Min(0.0f, pan);

            int idx = offset;
            for (int f = 0; f < length; f++)
            {
                // Advance the generators by the (fractional) ticks for this frame,
                // box-averaging the gated output across the sub-steps (cheap
                // anti-aliasing for the square waves).
                _tickAccum += _ticksPerSample;
                int steps = (int)_tickAccum;
                _tickAccum -= steps;

                float mono;
                if (silent)
                {
                    for (int s = 0; s < steps; s++) StepGenerators();
                    mono = 0f;
                }
                else if (steps <= 0)
                {
                    mono = ComputeSample();
                }
                else
                {
                    float acc = 0f;
                    for (int s = 0; s < steps; s++)
                    {
                        StepGenerators();
                        acc += ComputeSample();
                    }
                    mono = acc / steps;
                }

                float amp = mono * vol;
                buffer[idx++] = amp * leftGain;
                buffer[idx++] = amp * rightGain;
            }
            return length;
        }

        /// <summary>
        /// Scheduler tick — the machine ticks this chip at its clock rate
        /// (<see cref="PsgClockHz"/>). Advances the generators at clock/8, box-
        /// integrates the 250 kHz waveform down to the audio rate (anti-aliasing),
        /// runs the analog output stage, and pushes one mono sample to the mixer.
        /// </summary>
        /// <remarks>
        /// The generators run on a 250 kHz grid (clock/8) and the audio rate is far
        /// lower (44.1 kHz), so several generator states fall within each output
        /// sample. Rather than POINT-sampling whichever state lands on the output
        /// boundary (which aliases — high tones beat against the sample clock), each
        /// output sample is the AVERAGE of the waveform over its whole period: every
        /// chip tick adds the currently-held generator value to an accumulator, and
        /// the boundary tick is split by its fractional overlap so exactly one
        /// output-period's worth of signal is integrated. This is the weighted-
        /// average decimation Hatari performs from its 250 kHz internal buffer.
        /// </remarks>
        public override void Tick()
        {
            // Advance the 250 kHz generator grid; the output value is constant
            // between steps, so (re)compute it only when the generators change.
            if (++_clockDiv8 >= 8)
            {
                _clockDiv8 = 0;
                StepGenerators();
                _heldSample = (_soundState.Muted || !_soundState.Enabled) ? 0f : ComputeSample();
            }

            // Box-integrate the held value into the current output sample.
            _resampleAccum += _heldSample;
            _tickSampleAccum += 1.0;
            if (_tickSampleAccum < _tickSamplePeriod) return;

            // The boundary tick straddles two output samples — give this sample only
            // its share so it integrates EXACTLY one output period, and carry the
            // remainder into the next sample.
            double over = _tickSampleAccum - _tickSamplePeriod;
            float avg = (float)((_resampleAccum - _heldSample * over) / _tickSamplePeriod);
            _resampleAccum = (float)(_heldSample * over);
            _tickSampleAccum = over;

            ISoundMixer? mixer = _soundState.Mixer;
            if (mixer == null) return;

            // STF analog output stage on the unipolar signal, in the real-hardware
            // order: low-pass (RC) THEN high-pass (AC coupling).
            float sample = LowPassStf(avg);

            // AC-couple: strip the DC bias so the square waves are centred on zero
            // (no speaker offset / start thump).
            float y = sample - _dcX1 + (float)_dcPole * _dcY1;
            _dcX1 = sample;
            _dcY1 = y;
            mixer.PushSample(this, y);
        }

        /// <summary>Reset all sound-generator state to power-on defaults.</summary>
        private void ResetSound()
        {
            _clockDiv8 = 0;
            _tickSampleAccum = 0.0;
            _heldSample = 0f;
            _resampleAccum = 0f;
            _dcX1 = 0f;
            _dcY1 = 0f;
            _lpfX1 = 0f;
            _lpfY1 = 0f;
            for (int i = 0; i < 3; i++)
            {
                _toneCounter[i] = 0;
                _toneOutput[i] = 0;
            }
            _noiseCounter = 0;
            _noisePrescale = 0;
            _noiseRng = 1;            // LFSR seed — never all-zero (would lock up)
            _noiseOutput = 0;
            _envCounter = 0;
            _envStep = 0;
            _envVolume = 0;
            _envHolding = false;
            _envCurAttack = false;
            _envContinue = _envAttack0 = _envAlternate = _envHold = false;
            _tickAccum = 0.0;
            RecomputeStepRate();
        }

        /// <summary>Recompute the internal-tick-per-output-sample ratio.</summary>
        private void RecomputeStepRate()
        {
            // Render() path: generators run at masterClock / 8 relative to output rate.
            _ticksPerSample = (_clockHz / 8.0) / _sampleRate;
            // Tick() path: Tick() is called at the full clock rate; push one sample
            // every clock/sampleRate ticks.
            _tickSamplePeriod = (double)_clockHz / _sampleRate;
            // DC-blocker pole for the configured output rate (constant ~13.7 Hz fc).
            _dcPole = Math.Exp(-2.0 * Math.PI * DcCutoffHz / _sampleRate);

            // STF low-pass coefficients from the documented corner frequencies via
            // the bilinear transform: a = (1-K)/(1+K), b = (1-a)/2, K = tan(pi*fc/fs).
            double ku = Math.Tan(Math.PI * LpfCutoffUpHz / _sampleRate);
            _lpfAUp = (float)((1.0 - ku) / (1.0 + ku));
            _lpfBUp = (1f - _lpfAUp) * 0.5f;
            double kd = Math.Tan(Math.PI * LpfCutoffDownHz / _sampleRate);
            _lpfADown = (float)((1.0 - kd) / (1.0 + kd));
            _lpfBDown = (1f - _lpfADown) * 0.5f;
        }

        /// <summary>
        /// STF analog output low-pass — a first-order RC filter whose corner
        /// frequency differs for rising vs falling edges (the Q1 buffer's pull-up
        /// presents ~207 Ω → fc ≈ 7.7 kHz, the R8 pull-down ~795 Ω → fc ≈ 2.1 kHz).
        /// This asymmetry is what gives the ST its characteristic slightly-soft tone.
        /// </summary>
        /// <param name="x">The current unipolar PSG sample.</param>
        /// <returns>The low-pass-filtered sample.</returns>
        private float LowPassStf(float x)
        {
            float a, b;
            if (x >= _lpfY1) { a = _lpfAUp; b = _lpfBUp; }      // rising — higher fc
            else { a = _lpfADown; b = _lpfBDown; }              // falling — lower fc
            float y = b * (x + _lpfX1) + a * _lpfY1;
            _lpfX1 = x;
            _lpfY1 = y;
            return y;
        }

        /// <summary>
        /// (Re)start the envelope generator from the shape register (R13). Real
        /// hardware restarts on every write to R13, even when the value is unchanged.
        /// </summary>
        /// <param name="shape">The envelope-shape register value (low 4 bits used).</param>
        private void OnEnvelopeShapeWritten(byte shape)
        {
            _envContinue = (shape & 0x08) != 0;
            _envAttack0 = (shape & 0x04) != 0;
            _envAlternate = (shape & 0x02) != 0;
            _envHold = (shape & 0x01) != 0;

            _envCurAttack = _envAttack0;
            _envHolding = false;
            _envStep = 0;
            _envCounter = 0;
            _envVolume = _envCurAttack ? 0 : 31;
        }

        /// <summary>Advance every generator by one internal (clock/8) tick.</summary>
        private void StepGenerators()
        {
            StepTone(0, 0);
            StepTone(1, 2);
            StepTone(2, 4);
            StepNoise();
            StepEnvelope();
        }

        /// <summary>Step one tone channel's square-wave counter.</summary>
        /// <param name="ch">Channel index 0..2.</param>
        /// <param name="fineReg">Register index of the channel's fine-period byte (coarse is +1).</param>
        private void StepTone(int ch, int fineReg)
        {
            int period = ((_registers[fineReg + 1] & 0x0F) << 8) | _registers[fineReg];
            if (period == 0) period = 1;   // period 0 behaves as 1 on real hardware
            if (++_toneCounter[ch] >= period)
            {
                _toneCounter[ch] = 0;
                _toneOutput[ch] ^= 1;
            }
        }

        /// <summary>Step the noise counter + 17-bit LFSR.</summary>
        private void StepNoise()
        {
            int period = _registers[6] & 0x1F;
            if (period == 0) period = 1;
            if (++_noiseCounter >= period)
            {
                _noiseCounter = 0;
                // The noise generator clocks half as often as the tone generators
                // (clock/16, not clock/8) — the LFSR shifts on every SECOND period
                // expiry (Hatari sound.c: "noise counter is incremented twice
                // slower than tone counter").
                _noisePrescale ^= 1;
                if (_noisePrescale == 0)
                {
                    // 17-bit Galois LFSR, taps at bits 17 and 14 (the AY/YM noise
                    // polynomial), matching Hatari sound.c YM2149_RndCompute:
                    // RndRack = (RndRack >> 1) ^ 0x12000 when the LSB is set. Output
                    // is the new LSB.
                    if ((_noiseRng & 1u) != 0u) _noiseRng = (_noiseRng >> 1) ^ 0x12000u;
                    else _noiseRng >>= 1;
                    _noiseOutput = (int)(_noiseRng & 1u);
                }
            }
        }

        /// <summary>Step the envelope counter and advance its 32-step ramp.</summary>
        /// <remarks>
        /// The envelope advances ONE level every EP internal (clock/8 = 250 kHz)
        /// ticks — EP is the raw 16-bit period register (R11 low / R12 high), with NO
        /// extra multiplier (Hatari sound.c: <c>Env_count >= Env_per</c> at 250 kHz,
        /// <c>Env_per = (rHigh&lt;&lt;8)+rLow</c>). The full 32-step cycle therefore
        /// takes 32·EP ticks = <c>clock/(256·EP)</c> — which is the envelope REPEAT
        /// frequency, not the per-step rate. (A previous <c>32·EP</c> here made the
        /// envelope 32× too slow, so the system bell rang for ~5 s instead of ~0.15 s.)
        /// </remarks>
        private void StepEnvelope()
        {
            int period = (_registers[12] << 8) | _registers[11];
            if (period == 0) period = 1;
            if (++_envCounter >= period)
            {
                _envCounter = 0;
                AdvanceEnvelope();
            }
        }

        /// <summary>Advance the envelope one level, applying the shape state machine.</summary>
        private void AdvanceEnvelope()
        {
            if (_envHolding) return;

            if (_envStep < 31)
            {
                _envStep++;
            }
            else
            {
                // A full 0..31 ramp just completed.
                if (!_envContinue)
                {
                    // Shapes 0x0-0x7: single ramp, then silence held.
                    _envHolding = true;
                    _envVolume = 0;
                    return;
                }

                if (_envHold)
                {
                    // Ramp once, then hold. Alternate flips which end we hold at.
                    if (_envAlternate) _envCurAttack = !_envCurAttack;
                    _envHolding = true;
                    _envStep = 31;
                }
                else
                {
                    // Repeating: alternate → triangle (flip direction), else sawtooth.
                    if (_envAlternate) _envCurAttack = !_envCurAttack;
                    _envStep = 0;
                }
            }

            _envVolume = _envCurAttack ? _envStep : (31 - _envStep);
        }

        /// <summary>
        /// Compute the current mono PSG output (≈ 0..1) by mixing the three voices
        /// through the ST's resistor-divider summing network.
        /// </summary>
        /// <remarks>
        /// <para>
        /// On a real ST the three voice outputs are tied to a common node that has a
        /// pull-down to ground, so the combined output is the resistor-divider of the
        /// three voice conductances — NOT a linear sum. Modelling each voice as a
        /// conductance <c>gₙ</c> to a reference with a pull-down conductance
        /// <c>g_d</c>, the node output is <c>Σgₙ / (Σgₙ + g_d)</c>. Writing each
        /// voice's STANDALONE divider ratio (its single-voice output, which is what
        /// the per-voice DAC table already gives) as <c>dₙ = gₙ/(gₙ+g_d)</c>, the
        /// combined output simplifies — with <c>g_d</c> cancelling — to:
        /// </para>
        /// <para>
        /// <c>out = S / (S + 1)</c>, where <c>S = Σ dₙ/(1 − dₙ)</c>.
        /// </para>
        /// <para>
        /// This is PARAMETER-FREE and derived purely from the single-voice response:
        /// one voice reproduces its DAC level exactly (<c>out = d</c>), while two or
        /// three voices compress sub-linearly toward full scale, reproducing the real
        /// ST behaviour without copying any measured mixing table. The single free
        /// choice is <see cref="MixHeadroom"/> — how close a single voice at maximum
        /// sits to full scale (it sets how much the multi-voice sum can grow before
        /// saturating); it is documented and tunable below.
        /// </para>
        /// </remarks>
        /// <returns>The mixed mono sample for the current generator state.</returns>
        private float ComputeSample()
        {
            int mixer = _registers[7];
            float s = 0f;   // Σ dₙ/(1 − dₙ) over the active voices

            for (int c = 0; c < 3; c++)
            {
                // R7: bit c = tone DISABLE, bit c+3 = noise DISABLE (active high).
                bool toneOn = (mixer & (1 << c)) == 0;
                bool noiseOn = (mixer & (1 << (c + 3))) == 0;

                int t = toneOn ? _toneOutput[c] : 1;     // disabled source held high
                int n = noiseOn ? _noiseOutput : 1;
                if ((t & n) == 0) continue;               // channel gated off this sample

                int volReg = _registers[8 + c];
                float d;
                if ((volReg & 0x10) != 0)
                {
                    // Envelope mode — 5-bit shared level.
                    d = VolTable[_envVolume & 0x1F];
                }
                else
                {
                    // Fixed 4-bit volume mapped onto the 5-bit DAC. The mapping is
                    // volume5 = volume4*2+1, except 0→0 and 1→1 (Hatari sound.c
                    // YmVolume4to5), so [0,15] maps onto [0,31] with 0 silent and
                    // 15 = full scale.
                    d = VolTable[Vol4To5[volReg & 0x0F]];
                }

                if (d > 0f) s += d / (1f - d);            // voice conductance ratio
            }

            // Resistor-divider combination of the active voices (see remarks).
            return s / (s + 1f);
        }

        // Single-voice headroom: the divider ratio of ONE voice at maximum volume
        // (DAC index 31). It must be < 1 so the multi-voice resistor-divider sum has
        // room to grow before it saturates (see ComputeSample). It is the model's
        // only free parameter and is CALIBRATED to the real ST: the 2-voice/1-voice
        // ratio is 2/(1+MixHeadroom); the measured ST table (Hatari volumetable:
        // 1-voice max 34469, 2-voice max 55377) gives 55377/34469 = 1.607, so
        // MixHeadroom = 2/1.607 - 1 = 0.245. At this value three voices at max reach
        // ~0.49 (≈ 2.0x one voice), matching the measured ST's near-full-scale
        // 3-voice sum. Tune by ear without affecting the single-voice 1.5 dB/step
        // DAC shape.
        private const float MixHeadroom = 0.245f;

        /// <summary>
        /// Build the 32-entry logarithmic per-voice DAC table: index 0 = silence,
        /// then ~1.5 dB per step up to <see cref="MixHeadroom"/> at index 31.
        /// </summary>
        /// <remarks>
        /// The 1.5 dB/step law matches the measured ST single-voice DAC: the
        /// consecutive-step ratio is <c>10^(1.5/20) ≈ 1.189</c>, identical to the
        /// ratios in Hatari's measured <c>ymout1c5bit</c> table (e.g. 438/369,
        /// 521/438 ≈ 1.189), so this generated table reproduces the real per-voice
        /// levels without copying the measured data. The whole table is scaled by
        /// <see cref="MixHeadroom"/> so a single voice never reaches full scale,
        /// leaving room for the multi-voice divider mix in <see cref="ComputeSample"/>.
        /// </remarks>
        /// <returns>The per-voice divider-ratio table (each entry in [0, MixHeadroom]).</returns>
        private static float[] BuildVolumeTable()
        {
            float[] table = new float[32];
            table[0] = 0f;
            for (int i = 1; i < 32; i++)
            {
                // -1.5 dB per step below the per-voice maximum (index 31).
                table[i] = MixHeadroom * (float)Math.Pow(10.0, -1.5 * (31 - i) / 20.0);
            }
            return table;
        }
    }
}
