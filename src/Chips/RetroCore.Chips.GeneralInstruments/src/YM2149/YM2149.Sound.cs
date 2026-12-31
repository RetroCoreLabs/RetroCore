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
    /// every <c>EP</c> ticks, a whole turn in <c>256 * EP</c> clocks. <see cref="Render"/>
    /// is pull-driven by the host audio callback: for each output frame it advances
    /// the generators by the (fractional) number of internal ticks per output sample
    /// and box-averages the gated output to reduce aliasing.
    /// </para>
    /// <para>
    /// <b>Mixing.</b> Per channel the tone and noise bits are gated together (a
    /// disabled source is held high, per the AY mixer register R7), the result
    /// selects between 0 and the channel amplitude (fixed 4-bit volume or the shared
    /// 5-bit envelope level). The three outputs share one load resistor in the Atari ST,
    /// so three channels are about twice as loud as one, not three times. <see cref="Render"/>
    /// applies volume, pan and mute from <see cref="SoundChipState"/>; samples pushed to an
    /// <see cref="ISoundMixer"/> get volume and pan there.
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

        // ── Output circuit of the Atari ST (circuit diagram C100166, sheets 2 and 3) ─
        // The three outputs of the chip are tied together. R24 (1 kilohm) and C38 (0.1 microfarad) go from there
        // to ground, C37 (100 microfarad) to the base of the transistor Q1, which has R22 (5.1 kilohm, to +12 V)
        // and R25 (10 kilohm, to ground) for its bias and R26 (470 ohm) at its emitter. Q1 passes the voltage on
        // unchanged. Its own input resistance is R26 times its current gain; 100 is taken for the gain (assumed,
        // the diagram gives none) and matters little beside R22 and R25.
        private const double LoadOhms = 1_000.0;
        private const double BaseOhms = 1.0 / (1.0 / 5_100.0 + 1.0 / 10_000.0 + 1.0 / (470.0 * 100.0));
        private const double LoadFarads = 0.1e-6;
        private const double CouplingFarads = 100e-6;

        // The base circuit as a load on the chip, in units of R24's.
        private const double BaseLoad = LoadOhms / BaseOhms;

        // One output sample in units of R24 x C38, and the part of its voltage that C37 keeps over one sample.
        private double _loadStep = LoadStep(44100);
        private double _couplingKeep = CouplingKeep(44100);

        // The voltages on C38 and C37 as parts of the 5 V supply; the one on C37 without the steady base bias.
        private double _loadVoltage;
        private double _couplingVoltage;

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

        // ── Levels ──────────────────────────────────────────────────────────
        // The output of one channel at full level into 1 kilohm as a part of the 5 V supply: 1.15 V, the middle of
        // the 0.96 to 1.35 V in the YM2149 data sheet (electrical characteristics, "Maximum output voltage").
        private const double FullLevel = 1.15 / 5.0;

        // The conductance of one channel towards the supply for each of the 32 levels, in units of 1 / LoadOhms.
        private static readonly float[] LevelConductance = BuildLevelConductance();

        // YM2149 data sheet, section 2 and Fig. 1: every level is 0.841 times the one above it (1.5 dB, four steps
        // to one half), and the lowest level is 0. A voltage v at the load of a divider, as a part of the supply,
        // needs the conductance v / (1 - v).
        private static float[] BuildLevelConductance()
        {
            float[] table = new float[32];
            for (int level = 1; level < table.Length; level++)
            {
                double voltage = FullLevel * Math.Pow(2.0, (level - 31) / 4.0);
                table[level] = (float)(voltage / (1.0 - voltage));
            }
            return table;
        }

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
        /// output-period's worth of signal is integrated.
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

            mixer.PushSample(this, OutputCircuit(avg));
        }

        /// <summary>Reset all sound-generator state to power-on defaults.</summary>
        private void ResetSound()
        {
            _clockDiv8 = 0;
            _tickSampleAccum = 0.0;
            _heldSample = 0f;
            _resampleAccum = 0f;
            _loadVoltage = 0.0;
            _couplingVoltage = 0.0;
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

        /// <summary>
        /// Works out everything that depends on the clock of the chip or on the sample rate.
        /// </summary>
        private void RecomputeStepRate()
        {
            _ticksPerSample = _clockHz / 8.0 / _sampleRate;
            _tickSamplePeriod = (double)_clockHz / _sampleRate;
            _loadStep = LoadStep(_sampleRate);
            _couplingKeep = CouplingKeep(_sampleRate);
        }

        private static double LoadStep(int sampleRate) => 1.0 / (sampleRate * LoadOhms * LoadFarads);

        private static double CouplingKeep(int sampleRate) => Math.Exp(-1.0 / (sampleRate * BaseOhms * CouplingFarads));

        /// <summary>
        /// The output circuit of the ST over one output sample.
        /// </summary>
        /// <remarks>
        /// C38 takes the high tones away. The chip charges it through its own resistance, which is lower the
        /// louder it plays, so the corner frequency goes up with the level: 2.1 kHz in silence, 2.6 kHz with one
        /// channel at full level, 3.5 kHz with three. These follow from the parts and the data sheet's output
        /// voltage. That the outputs act as resistors towards the supply is an assumption: the data sheet does
        /// not show their inside. C37 takes the steady part of the voltage away, below 0.4 Hz. The level of the
        /// chip is taken as steady over one output sample.
        /// </remarks>
        /// <param name="level">The mean of <see cref="ComputeSample"/> over the sample.</param>
        /// <returns>The alternating voltage at the base of Q1, as a part of the 5 V supply.</returns>
        private float OutputCircuit(float level)
        {
            // C38 goes towards the voltage at which the currents of the chip, R24 and the base circuit cancel.
            double chip = level / (1.0 - level);    // the conductance that gives this level, see ComputeSample
            double all = chip + 1.0 + BaseLoad;
            double target = (chip + BaseLoad * _couplingVoltage) / all;
            _loadVoltage = target + (_loadVoltage - target) * Math.Exp(-_loadStep * all);

            _couplingVoltage = _loadVoltage + (_couplingVoltage - _loadVoltage) * _couplingKeep;
            return (float)(_loadVoltage - _couplingVoltage);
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

        /// <summary>
        /// Counts the noise period and shifts the noise register when it is over.
        /// </summary>
        /// <remarks>
        /// The noise frequency is clock / (16 x NP) (YM2149 data sheet, "Setting of noise generator",
        /// register 6), so there is a shift every 2 x NP of these ticks. The data sheet calls the noise only
        /// "pseudo-random". The register has 17 bits, its lowest bit is the output, and the new top bit is bit 0
        /// exclusive-or bit 3; it runs through 131071 states.
        /// </remarks>
        private void StepNoise()
        {
            _noisePrescale ^= 1;
            if (_noisePrescale != 0) return;

            int period = Math.Max(_registers[6] & 0x1F, 1);
            if (++_noiseCounter < period) return;

            _noiseCounter = 0;
            uint newBit = (_noiseRng ^ (_noiseRng >> 3)) & 1;
            _noiseRng = (_noiseRng >> 1) | (newBit << 16);
            _noiseOutput = (int)(_noiseRng & 1);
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
        /// The voltage of the three joined outputs as they stand now, as a part of the 5 V supply.
        /// </summary>
        /// <remarks>
        /// The ST ties the three outputs to one load resistor (circuit diagram C100166), so they do not add up:
        /// each is a resistance towards the supply, and all share the load. With s the sum of their conductances
        /// in units of the load's, the voltage is s / (1 + s). One channel at full level gives 0.230, two 0.374
        /// (1.62 times one) and three 0.473 (2.05 times one). Quiet channels nearly add up.
        /// </remarks>
        /// <returns>0 for silence, up to 0.473.</returns>
        private float ComputeSample()
        {
            int mixer = _registers[7];
            float sum = ChannelConductance(0, mixer) + ChannelConductance(1, mixer) + ChannelConductance(2, mixer);
            return sum / (1f + sum);
        }

        /// <summary>
        /// The conductance of one output as it stands now.
        /// </summary>
        /// <remarks>
        /// A mixer bit of 1 switches a source off, which holds it high: with both off the output stays at the level
        /// of the volume register, and programs play recorded sound that way. The 4-bit volume n is the 5-bit
        /// envelope level 2n + 1, and volume 0 is silence (data sheet, Fig. 1, the numbers on both halves).
        /// </remarks>
        /// <param name="channel">0 to 2.</param>
        /// <param name="mixer">Register 7: bits 0 to 2 for the tones, 3 to 5 for the noise.</param>
        /// <returns>The conductance in units of the load's.</returns>
        private float ChannelConductance(int channel, int mixer)
        {
            int tone = _toneOutput[channel] | (mixer >> channel);
            int noise = _noiseOutput | (mixer >> (channel + 3));
            if ((tone & noise & 1) == 0) return 0f;

            int volume = _registers[8 + channel];
            int level = (volume & 0x10) != 0 ? _envVolume : volume & 0x0F;
            if ((volume & 0x10) == 0 && level != 0) level = 2 * level + 1;
            return LevelConductance[level];
        }

    }
}
