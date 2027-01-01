//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.TexasInstruments
{
    /// <summary>
    /// Texas Instruments SN76489 Programmable Sound Generator (PSG).
    /// </summary>
    /// <remarks>
    /// Four sound sources mixed to one mono output:
    ///  - three independent square-wave TONE channels, each with a 10-bit period.
    ///  - one NOISE channel driven by a 15-bit linear-feedback shift register,
    ///    switchable between white noise (two taps) and periodic noise (one tap).
    ///
    /// Each of the four channels has its own 4-bit ATTENUATOR: a logarithmic
    /// volume control of ~2 dB per step, where 0 = full volume and 0xF = silence.
    ///
    /// Timing: the input clock (4 MHz on the BBC Micro) is divided by 16 to make
    /// the internal channel clock (250 kHz). A tone channel's output toggles every
    /// time its counter counts down its 10-bit period, so the tone frequency is
    /// <c>clock / (32 * period)</c>. The noise LFSR shifts at a rate selected from
    /// N/512, N/1024, N/2048, or twice tone-channel-2's frequency.
    ///
    /// Register write protocol (one 8-bit data bus, the chip latches the target):
    ///  - LATCH byte (bit 7 = 1): bits 6-5 select the channel, bit 4 selects
    ///    volume-vs-tone, bits 3-0 carry the low data nibble.
    ///  - DATA byte (bit 7 = 0): bits 5-0 are the high 6 bits of a 10-bit tone
    ///    period (or another volume / noise-control update to the latched channel).
    ///
    /// Implements <see cref="ISoundChip"/> with both audio paths, matching the
    /// established YM2149 idiom in this repo:
    ///  - <see cref="Render"/> (pull): the host audio callback asks for stereo
    ///    frames; the generators are advanced by the fractional number of internal
    ///    ticks per output sample and box-averaged for cheap anti-aliasing.
    ///  - <see cref="Tick"/> (push): the scheduler ticks the chip at its input
    ///    clock; every 16th tick advances the generators, and one mono sample is
    ///    DC-blocked and pushed into the bound <see cref="ISoundMixer"/>.
    ///
    /// Reference: SN76489AN datasheet; constants cross-checked against MAME
    /// sn76496.cpp (clean-room reimplementation — no code copied).
    /// </remarks>
    // NOTE on Cli chip-browser decoration (retrocore-chip-cli-decoration skill):
    // The SN76489 is WRITE-ONLY and not on the CPU's address bus — it has no readable
    // registers and its 8 internal registers are reached through a single-byte
    // latch/data protocol (see Write), not a memory window. So it implements neither
    // IIODevice nor IMemoryDevice and [ChipRegisterMap] does NOT apply; chip.read /
    // chip.ports are not meaningful for it. [ChipIndirectRegisterMap] shows what the 8 internal
    // registers hold instead. The sound.* commands DO apply — the [Chip]
    // attribute below sets Channels / HasNoiseGenerator / HasEnvelopeGenerator, and
    // the host machine exposes the SoundMixer as a public property for sound.mixer.
    [Chip(4_000_000,
        Name = "SN76489",
        Description = "Programmable Sound Generator — 3 square-wave tones + 15-bit-LFSR noise, 4-bit per-channel attenuation",
        Manufacturer = "Texas Instruments",
        PartNumber = "SN76489",
        Year = 1980,
        Channels = 4,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = false)]
    [ChipIndirectRegisterMap(typeof(SN76489Register), RegisterWidthBytes = 2)]
    public sealed class SN76489 : ChipBase, ISoundChip, IIndirectRegisterFile
    {
        // ── Fixed chip constants (SN76489 / SN76489A) ────────────────────────────

        /// <summary>The input clock is divided by 16 to make the internal channel clock.</summary>
        public const int ClockDivider = 16;

        /// <summary>15-bit LFSR: the bit set on feedback (bit 14) when the register reloads.</summary>
        private const int NoiseFeedbackBit = 0x4000;

        /// <summary>Power-on / noise-write LFSR seed — a single high bit, never all-zero (which would lock the LFSR).</summary>
        private const int NoiseSeed = 0x4000;

        /// <summary>
        /// Per-channel amplitude for each 4-bit attenuation value. Index 0 = full
        /// volume, each step is -2 dB, index 0xF = silence. Generated analytically
        /// from the datasheet 2 dB/step law (so no measured table is copied), then
        /// normalised so a single channel peaks at 1/4 of full scale — four channels
        /// summed therefore stay within +/-1.0.
        /// </summary>
        private static readonly float[] AttenuationTable = BuildAttenuationTable();

        // ── Live register state ──────────────────────────────────────────────────
        private readonly int[] _tonePeriod = new int[3];   // 10-bit period for tone channels 0..2
        private readonly int[] _attenuation = new int[4];   // 4-bit attenuator: [0..2]=tones, [3]=noise
        private int _noiseControl;                          // low 3 bits: bits 0-1 rate, bit 2 white/periodic
        private int _latchedRegister;                       // 0..7, the last register a latch byte selected

        // ── Live generator state ─────────────────────────────────────────────────
        private readonly int[] _toneCounter = new int[3];
        private readonly int[] _toneOutput = new int[3];    // current square level 0/1
        private int _noiseCounter;
        private int _noiseShift = NoiseSeed;                // 15-bit LFSR
        private int _noiseOutput;                           // current noise level 0/1

        // ── ISoundChip / resampling plumbing (mirrors YM2149) ────────────────────
        private readonly SoundChipState _soundState = new SoundChipState();
        private int _clockHz = 4_000_000;
        private int _sampleRate = 44100;

        // Render() path: fractional internal (clock/16) generator ticks per output
        // sample, plus the running remainder so no ticks are dropped.
        private double _ticksPerSample = (4_000_000.0 / ClockDivider) / 44100.0;
        private double _tickAccum;

        // Tick() push path: Tick() is called at the full input clock; step the
        // generators every 16th tick and push one output sample every
        // clock/sampleRate ticks, box-integrating the 250 kHz grid down to the
        // audio rate (anti-aliasing), then DC-blocking the unipolar sum.
        private int _clockDiv;                  // 0..15 divider for the clock/16 step
        private double _tickSampleAccum;
        private double _tickSamplePeriod = 4_000_000.0 / 44100.0;
        private float _heldSample;              // current 250 kHz generator output (held between steps)
        private float _resampleAccum;           // running box-integral toward the current output sample

        // First-order DC-blocking high-pass on the push path (the PSG output is
        // unipolar 0..1 and carries a DC bias; real boards AC-couple it away).
        // y[n] = x[n] - x[n-1] + pole*y[n-1], pole set for ~13.7 Hz at the output rate.
        private const double DcCutoffHz = 13.7;
        private double _dcPole = 0.99804;
        private float _dcX1;
        private float _dcY1;

        /// <summary>Construct the PSG. <paramref name="name"/> is the diagnostic instance label.</summary>
        public SN76489(string name = "SN76489")
        {
            Name = name;
            Reset();
        }

        /// <inheritdoc/>
        public SoundChipState SoundState => _soundState;

        /// <summary>
        /// Input clock fed to the chip, in Hz. Defaults to the BBC Micro's 4 MHz.
        /// The internal generators run at this divided by <see cref="ClockDivider"/>.
        /// Updating it recomputes the internal step rate.
        /// </summary>
        public int ClockHz
        {
            get => _clockHz;
            set
            {
                if (value > 0)
                {
                    _clockHz = value;
                    RecomputeStepRate();
                }
            }
        }

        // ── Register write ───────────────────────────────────────────────────────

        /// <summary>
        /// Write one byte to the chip's data bus, following the latch/data protocol.
        /// On the BBC Micro this byte arrives on the system VIA's port A and is
        /// strobed in by the addressable latch's sound-write line.
        /// </summary>
        /// <param name="data">The byte presented on D0-D7.</param>
        public void Write(byte data)
        {
            if ((data & 0x80) != 0)
            {
                // LATCH byte: select the register and load the low data nibble.
                _latchedRegister = (data >> 4) & 0x07;
                ApplyLowNibble(data);
            }
            else
            {
                // DATA byte: update the previously latched register.
                ApplyHighData(data);
            }
        }

        /// <summary>Apply the low 4 data bits of a latch byte to the currently selected register.</summary>
        private void ApplyLowNibble(byte data)
        {
            int channel = (_latchedRegister >> 1) & 0x03;
            bool isVolume = (_latchedRegister & 1) != 0;

            if (isVolume)
            {
                _attenuation[channel] = data & 0x0F;
            }
            else if (_latchedRegister == 6)
            {
                // Noise control — writing it also resets the LFSR (datasheet).
                _noiseControl = data & 0x07;
                _noiseShift = NoiseSeed;
            }
            else
            {
                // Tone period low 4 bits.
                _tonePeriod[channel] = (_tonePeriod[channel] & 0x3F0) | (data & 0x0F);
            }
        }

        /// <summary>Apply a data byte (bit 7 = 0) to the previously latched register.</summary>
        private void ApplyHighData(byte data)
        {
            int channel = (_latchedRegister >> 1) & 0x03;
            bool isVolume = (_latchedRegister & 1) != 0;

            if (isVolume)
            {
                _attenuation[channel] = data & 0x0F;
            }
            else if (_latchedRegister == 6)
            {
                _noiseControl = data & 0x07;
                _noiseShift = NoiseSeed;
            }
            else
            {
                // Tone period high 6 bits → bits 9..4 of the 10-bit period.
                _tonePeriod[channel] = (_tonePeriod[channel] & 0x0F) | ((data & 0x3F) << 4);
            }
        }

        // ── Inspection helpers (for the chip CLI / unit tests) ───────────────────

        /// <summary>Current 10-bit period of a tone channel (0..2).</summary>
        /// <param name="channel">
        /// The tone channel, 0 to 2. The noise channel, 3, has no period of its own.
        /// </param>
        /// <returns>
        /// The period.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The chip has no tone channel with that number.
        /// </exception>
        public int GetTonePeriod(int channel)
        {
            // A number outside 0 to 2 is refused by name. It was masked to two bits before, which
            // answered channel 4 with the period of channel 0 and broke on channel 3.
            if ((uint)channel >= (uint)_tonePeriod.Length)
                throw new ArgumentOutOfRangeException(nameof(channel), channel, "The SN76489 has tone channels 0 to 2.");
            return _tonePeriod[channel];
        }

        /// <summary>Current 4-bit attenuation of a channel (0..2 tones, 3 noise). 0 = loudest, 0xF = silent.</summary>
        /// <param name="channel">
        /// The channel, 0 to 2 for the tones and 3 for the noise.
        /// </param>
        /// <returns>
        /// The attenuation.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The chip has no channel with that number.
        /// </exception>
        public int GetAttenuation(int channel)
        {
            if ((uint)channel >= (uint)_attenuation.Length)
                throw new ArgumentOutOfRangeException(nameof(channel), channel, "The SN76489 has channels 0 to 3.");
            return _attenuation[channel];
        }

        /// <summary>Current noise control register (bits 0-1 = shift rate, bit 2 = white/periodic).</summary>
        public int NoiseControl => _noiseControl;

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of the register; <see cref="PeekIndirectRegister16"/> gives all of it.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The registers have the numbers of the chip's latch byte: a period and an attenuation for each channel in turn.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex > (int)SN76489Register.NoiseAttenuation) return 0;
            if ((registerIndex & 1) != 0) return (ushort)_attenuation[registerIndex >> 1];
            return (ushort)(registerIndex == (int)SN76489Register.NoiseControl ? _noiseControl : _tonePeriod[registerIndex >> 1]);
        }

        /// <summary>Current 15-bit LFSR value (for tests / diagnostics).</summary>
        public int NoiseShiftRegister => _noiseShift;

        // ── ISoundChip ───────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0) return;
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
            // Linear pan: -1 → full left, +1 → full right.
            float leftGain = 1.0f - Math.Max(0.0f, pan);
            float rightGain = 1.0f + Math.Min(0.0f, pan);

            int idx = offset;
            for (int f = 0; f < length; f++)
            {
                // Advance the generators by the (fractional) ticks for this frame,
                // box-averaging the gated output across the sub-steps.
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
        /// Scheduler tick — must be called at the chip's input clock
        /// (<see cref="ClockHz"/>). Advances the generators at clock/16, box-
        /// integrates the 250 kHz waveform down to the audio rate, DC-blocks it, and
        /// pushes one mono sample into the registered mixer.
        /// </summary>
        public override void Tick()
        {
            if (++_clockDiv >= ClockDivider)
            {
                _clockDiv = 0;
                StepGenerators();
                _heldSample = (_soundState.Muted || !_soundState.Enabled) ? 0f : ComputeSample();
            }

            // Box-integrate the held value toward the current output sample.
            _resampleAccum += _heldSample;
            _tickSampleAccum += 1.0;
            if (_tickSampleAccum < _tickSamplePeriod) return;

            // The boundary tick straddles two output samples — give this sample only
            // its share so it integrates exactly one output period, carry the rest.
            double over = _tickSampleAccum - _tickSamplePeriod;
            float avg = (float)((_resampleAccum - _heldSample * over) / _tickSamplePeriod);
            _resampleAccum = (float)(_heldSample * over);
            _tickSampleAccum = over;

            ISoundMixer? mixer = _soundState.Mixer;
            if (mixer == null) return;

            // AC-couple: strip the DC bias so the square waves are centred on zero.
            float y = avg - _dcX1 + (float)_dcPole * _dcY1;
            _dcX1 = avg;
            _dcY1 = y;
            mixer.PushSample(this, y);    // the mixer applies SoundState.Volume
        }

        /// <summary>Most recent unipolar mono mix (0..1) — exposed for unit tests.</summary>
        public float CurrentSample => ComputeSample();

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            for (int i = 0; i < 3; i++)
            {
                _tonePeriod[i] = 0;
                _toneCounter[i] = 0;
                _toneOutput[i] = 0;
            }
            // Power-on: all four attenuators are at maximum attenuation (silent),
            // matching real SN76489 behaviour so a reset cannot leave a stuck tone.
            for (int i = 0; i < 4; i++) _attenuation[i] = 0x0F;

            _noiseControl = 0;
            _latchedRegister = 0;
            _noiseCounter = 0;
            _noiseShift = NoiseSeed;
            _noiseOutput = 0;

            _clockDiv = 0;
            _tickAccum = 0.0;
            _tickSampleAccum = 0.0;
            _heldSample = 0f;
            _resampleAccum = 0f;
            _dcX1 = 0f;
            _dcY1 = 0f;
            RecomputeStepRate();
        }

        // ── Generators ───────────────────────────────────────────────────────────

        /// <summary>Advance every generator by one internal (clock/16) tick.</summary>
        private void StepGenerators()
        {
            StepTone(0);
            StepTone(1);
            StepTone(2);
            StepNoise();
        }

        /// <summary>Step one tone channel's square-wave counter.</summary>
        /// <param name="channel">Tone channel index 0..2.</param>
        private void StepTone(int channel)
        {
            int period = _tonePeriod[channel];
            // A period register of 0 behaves as the maximum 0x400 (1024) on the
            // SN76489 (non-Sega behaviour) — a near-DC, inaudible tone.
            if (period == 0) period = 0x400;

            if (--_toneCounter[channel] <= 0)
            {
                _toneCounter[channel] = period;
                _toneOutput[channel] ^= 1;
            }
        }

        /// <summary>Step the noise counter and (when it expires) shift the LFSR.</summary>
        private void StepNoise()
        {
            if (--_noiseCounter > 0) return;

            _noiseCounter = NoisePeriod();

            // White noise XORs taps at bits 0 and 1; periodic noise uses bit 0 only.
            bool white = (_noiseControl & 0x04) != 0;
            int feedback = _noiseShift & 0x01;
            if (white)
                feedback ^= (_noiseShift >> 1) & 0x01;

            _noiseShift >>= 1;
            if (feedback != 0)
                _noiseShift |= NoiseFeedbackBit;

            _noiseOutput = _noiseShift & 0x01;
        }

        /// <summary>Noise shift period in internal (clock/16) ticks, per the noise-control rate bits.</summary>
        private int NoisePeriod()
        {
            switch (_noiseControl & 0x03)
            {
                case 0: return 0x20;                     // N/512
                case 1: return 0x40;                     // N/1024
                case 2: return 0x80;                     // N/2048
                default:                                 // 3 → twice tone-channel-2's period
                    int p = _tonePeriod[2];
                    if (p == 0) p = 0x400;
                    return p << 1;
            }
        }

        /// <summary>
        /// Compute the current unipolar mono mix (0..1): sum each channel's
        /// attenuated amplitude when its square / noise output is high.
        /// </summary>
        private float ComputeSample()
        {
            float sum = 0f;
            if (_toneOutput[0] != 0) sum += AttenuationTable[_attenuation[0]];
            if (_toneOutput[1] != 0) sum += AttenuationTable[_attenuation[1]];
            if (_toneOutput[2] != 0) sum += AttenuationTable[_attenuation[2]];
            if (_noiseOutput != 0) sum += AttenuationTable[_attenuation[3]];
            return sum;
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        private void RecomputeStepRate()
        {
            _ticksPerSample = (_clockHz / (double)ClockDivider) / _sampleRate;
            _tickSamplePeriod = (double)_clockHz / _sampleRate;
            _dcPole = Math.Exp(-2.0 * Math.PI * DcCutoffHz / _sampleRate);
        }

        /// <summary>
        /// Build the 16-entry per-channel amplitude table: index 0 = full volume,
        /// -2 dB per step, index 0xF = silence. Each channel peaks at 1/4 full scale
        /// so all four summed stay within +/-1.0.
        /// </summary>
        private static float[] BuildAttenuationTable()
        {
            float[] table = new float[16];
            const float channelPeak = 0.25f;   // four channels → unity at full scale
            for (int a = 0; a < 15; a++)
            {
                // -2 dB per attenuation step: amplitude = peak * 10^(-2*a/20).
                table[a] = channelPeak * (float)Math.Pow(10.0, -2.0 * a / 20.0);
            }
            table[15] = 0f;                    // 0xF = silence
            return table;
        }
    }
}
