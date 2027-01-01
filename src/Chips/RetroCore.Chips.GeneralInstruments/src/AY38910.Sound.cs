//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.GeneralInstruments
{
    // The sound: three square waves, noise, the envelope, and the three outputs brought together.
    //
    // Time is counted in units that make one clock and one sample whole numbers: a clock lasts 2 * sample rate units
    // and a sample as many units as the constructor's frequency, which is twice the clock. The samples so never drift
    // against the clock. Within a sample the chip goes from one change of the output to the next, and the sample is
    // the mean of the wave over the time it lasts.
    public partial class AY38910
    {
        private const int ClocksPerStep = 8;
        private const int ClocksPerStepLog2 = 3;

        // "A 16-state per cycle envelope pattern" (GI page 25).
        private const int EnvelopeLevels = 16;
        private const int Levels = 16;

        // The sample value is summed in whole numbers, so it does not matter in how many parts a sample is made.
        private const int LevelOne = 1 << 20;

        // Volts between an output and ground for the 16 fixed levels, measured on one AY-3-8912 (Matthew Westcott, "AY
        // output measurements", newsgroup comp.sys.sinclair, 21 December 2001: channel C, pin 1 to pin 6). GI's own
        // figure gives "normalized" steps for a few levels only, 1, .707, .5, .303, .25, .1515 and .125 V (page 29,
        // Fig. 9), and the chip measured does not follow it: its level 14 stands at .82 of level 15.
        private static ReadOnlySpan<double> MeasuredVolts =>
        [
            1.147, 1.162, 1.169, 1.178, 1.192, 1.213, 1.238, 1.299,
            1.336, 1.457, 1.573, 1.707, 1.882, 2.06, 2.32, 2.58,
        ];

        // The output for each combination of three 4-bit levels: A in bits 3-0, B in 7-4, C in 11-8.
        private static readonly int[] s_tiedTogether = MakeTiedTogether();
        private static readonly int[] s_ownResistors = MakeOwnResistors();

        // The bits of such a combination that belong to the channels let through: channel A is bit 0 of the index.
        private static readonly int[] s_channelBits = [0x000, 0x00F, 0x0F0, 0x0FF, 0xF00, 0xF0F, 0xFF0, 0xFFF];

        private readonly AY38910Coupling _coupling;
        private readonly long _sampleUnits;
        private readonly float _volume;
        private int _sampleRate;
        private AY38910OutputWiring _wiring;

        private ToneGenerator _toneA;
        private ToneGenerator _toneB;
        private ToneGenerator _toneC;
        private NoiseGenerator _noise;
        private EnvelopeGenerator _envelope = new EnvelopeGenerator(EnvelopeLevels);

        // The registers as the sources use them.
        private int _periodA;
        private int _periodB;
        private int _periodC;
        private int _noiseSteps;
        private int _envelopeSteps;
        private int _toneOff;
        private int _noiseOff;
        private int _fixedLevels;
        private int _envelopeChannels;

        // Clocks of the step that is going on.
        private int _clockInStep;

        private int[] _output = s_tiedTogether;
        private int _level;
        private long _unitsDone;
        private long _sum;

        // The level of the clock that filled the sample: what that clock has too much belongs to the next one.
        private int _levelAtEnd;

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// How the board brings the three outputs together.
        /// </summary>
        public AY38910OutputWiring OutputWiring
        {
            get => _wiring;
            set
            {
                CatchUp();
                _wiring = value;
                _output = value == AY38910OutputWiring.OwnResistors ? s_ownResistors : s_tiedTogether;
                UpdateLevel();
            }
        }

        /// <summary>
        /// Sets the rate of the samples. The one being made is dropped, because its length changes.
        /// </summary>
        /// <param name="hz">
        /// The rate in Hz. Values of 0 and less are ignored.
        /// </param>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0) return;
            CatchUp();
            _sampleRate = hz;
            _coupling.SetSampleRate(hz);
            DropSample();
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            CatchUp();
            SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>
        /// Runs the chip for a number of samples and gives them for both sides, with the volume, pan and mute of
        /// <see cref="SoundState"/>.
        /// </summary>
        /// <remarks>
        /// This is the voltage on the chip's pins. The capacitor behind them works on the samples that go to the mixer.
        /// </remarks>
        /// <param name="buffer">
        /// Takes the samples: left, right, left, right.
        /// </param>
        /// <param name="offset">
        /// Where the first one goes.
        /// </param>
        /// <param name="length">
        /// The number of pairs.
        /// </param>
        /// <returns>
        /// The number of pairs made.
        /// </returns>
        public int Render(float[] buffer, int offset, int length)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            CatchUp();
            float volume = SoundState.Enabled && !SoundState.Muted ? SoundState.Volume : 0f;
            float pan = SoundState.Pan;

            // The same rule as the mixer: panning to one side turns the other side down.
            float left = pan > 0f ? volume * (1f - pan) : volume;
            float right = pan < 0f ? volume * (1f + pan) : volume;

            for (int i = 0; i < length; i++)
            {
                float sample;
                while (!PlayClocks(long.MaxValue, out _, out sample))
                {
                }

                buffer[offset + (2 * i)] = sample * left;
                buffer[offset + (2 * i) + 1] = sample * right;
            }

            _clocksToSample = 1;
            return length;
        }

        private static int[] MakeTiedTogether()
        {
            // An output pulls the common wire up to the 5 V supply, and a resistor pulls it down to ground. GI's circuit
            // has 1 kilohm there (page 34, Fig. 16). The measurement does not say what the output was loaded with; the
            // same 1 kilohm is taken. An output that alone makes V volts over 1 kilohm then conducts V / (5 - V)
            // millisiemens, and three of them together give 5 S / (1 + S) volts, where S is the sum. One, two and three
            // loud channels so stand at 1, 1.55 and 1.90. GI's photo of three mixed tones shows 1, 1.58 and 1.98 (page
            // 31, Fig. 13).
            const double SupplyVolts = 5.0;
            ReadOnlySpan<double> volts = MeasuredVolts;
            Span<double> conducts = stackalloc double[Levels];
            for (int level = 0; level < Levels; level++) conducts[level] = volts[level] / (SupplyVolts - volts[level]);

            double silence = Together(3 * conducts[0]);
            double scale = LevelOne / (Together((2 * conducts[0]) + conducts[Levels - 1]) - silence);
            int[] table = new int[Levels * Levels * Levels];
            for (int i = 0; i < table.Length; i++)
            {
                double sum = conducts[i & 15] + conducts[(i >> 4) & 15] + conducts[i >> 8];
                table[i] = (int)Math.Round((Together(sum) - silence) * scale);
            }

            return table;

            static double Together(double conductance) => SupplyVolts * conductance / (1.0 + conductance);
        }

        private static int[] MakeOwnResistors()
        {
            // The ZX Spectrum 128 has 1.8 kilohm from each output to the base of transistor TR15, which a resistor from
            // its collector holds at one voltage (Ian Worsley, "ZX Spectrum+ 128k digital circuit schematic diagram",
            // revision 2.0, 2001: R139 to R143). No output then sees the two others, and the currents add up.
            ReadOnlySpan<double> volts = MeasuredVolts;
            double scale = LevelOne / (volts[Levels - 1] - volts[0]);
            int[] table = new int[Levels * Levels * Levels];
            for (int i = 0; i < table.Length; i++)
            {
                double sum = volts[i & 15] + volts[(i >> 4) & 15] + volts[i >> 8] - (3 * volts[0]);
                table[i] = (int)Math.Round(sum * scale);
            }

            return table;
        }

        private void ResetSound()
        {
            _toneA = default;
            _toneB = default;
            _toneC = default;
            _noise = default;
            _clockInStep = 0;
            for (int i = 0; i < PortLatch; i++) SoundRegisterWritten(i);
            DropSample();
        }

        private void DropSample()
        {
            _clocksToSample = 1;
            _unitsDone = 0;
            _sum = 0;
        }

        /// <summary>
        /// Takes over a register of the sound part after a write.
        /// </summary>
        /// <param name="index">
        /// The number of the register.
        /// </param>
        private void SoundRegisterWritten(int index)
        {
            byte[] r = _registers;
            switch (index)
            {
                case 0 or 1:
                    _periodA = r[0] | (r[1] << 8);
                    break;
                case 2 or 3:
                    _periodB = r[2] | (r[3] << 8);
                    break;
                case 4 or 5:
                    _periodC = r[4] | (r[5] << 8);
                    break;
                case 6:
                    _noiseSteps = NoiseGenerator.StepsPerBit(r[6]);
                    break;
                case Enable:
                    _toneOff = r[Enable] & 7;
                    _noiseOff = (r[Enable] >> 3) & 7;
                    break;
                case 11 or 12:
                    // The envelope repeats at clock / 256 EP (GI page 24) and has 16 levels, so one level lasts 16 EP
                    // clocks. The lowest period is 1 (GI page 24); what 0 does is not said, and it counts as 1.
                    _envelopeSteps = 2 * Math.Max(r[11] | (r[12] << 8), 1);
                    break;
                case EnvelopeShape:
                    _envelope.Start(r[EnvelopeShape]);
                    break;
                default:
                    AmplitudeWritten(index - AmplitudeA);
                    break;
            }

            UpdateLevel();
        }

        private void AmplitudeWritten(int channel)
        {
            // "When M=1 ... the amplitude of each channel is determined by the envelope" (GI page 22).
            int amplitude = _registers[AmplitudeA + channel];
            int shift = 4 * channel;
            int nibble = 15 << shift;
            bool fromEnvelope = (amplitude & (int)AY38910AmplitudeBits.Envelope) != 0;
            _fixedLevels = (_fixedLevels & ~nibble) | (fromEnvelope ? 0 : amplitude << shift);
            _envelopeChannels = (_envelopeChannels & ~nibble) | (fromEnvelope ? nibble : 0);
        }

        /// <summary>
        /// Works out what the three outputs give together now.
        /// </summary>
        private void UpdateLevel()
        {
            // A 0 in register 7 lets the tone or the noise through. With both shut off the channel stays at its level:
            // "Disabling noise and tone does not turn off a channel. Turning a channel off can only be accomplished by
            // writing all zeroes into the corresponding Amplitude Control register" (GI page 21). Programs play
            // recorded sound that way.
            int tones = _toneA.Bit | (_toneB.Bit << 1) | (_toneC.Bit << 2);
            int open = (tones | _toneOff) & (-_noise.Bit | _noiseOff) & 7;
            int levels = _fixedLevels | ((_envelope.Level * 0x111) & _envelopeChannels);
            _level = _output[levels & s_channelBits[open]];
        }

        /// <summary>
        /// Runs the chip until a sample is full or the clocks are used up, whichever comes first.
        /// </summary>
        /// <param name="clocks">
        /// The clocks to run.
        /// </param>
        /// <param name="clocksLeft">
        /// The clocks not run.
        /// </param>
        /// <param name="sample">
        /// The sample, when one is full.
        /// </param>
        /// <returns>
        /// True when a sample is full.
        /// </returns>
        private bool PlayClocks(long clocks, out long clocksLeft, out float sample)
        {
            long unitsPerClock = 2L * _sampleRate;

            // At a sample rate above the clock one clock can fill more than one sample.
            if (_unitsDone >= _sampleUnits)
            {
                clocksLeft = clocks;
                sample = TakeSample();
                return true;
            }

            while (clocks > 0)
            {
                // To the next change of the output, or to the clock that fills the sample.
                long toChange = ((long)StepsToChange() << ClocksPerStepLog2) - _clockInStep;
                long part = Math.Min(clocks, Math.Min(toChange, ClocksToSample()));

                clocks -= part;
                _sum += _level * (part * unitsPerClock);
                _unitsDone += part * unitsPerClock;
                int playedAt = _level;
                if (_clockInStep + part >= ClocksPerStep) AdvanceSources(part);
                else _clockInStep += (int)part;

                if (_unitsDone < _sampleUnits) continue;
                _levelAtEnd = playedAt;
                clocksLeft = clocks;
                sample = TakeSample();
                return true;
            }

            clocksLeft = 0;
            sample = 0f;
            return false;
        }

        private float TakeSample()
        {
            _unitsDone -= _sampleUnits;
            long rest = _levelAtEnd * _unitsDone;
            double mean = (double)(_sum - rest) / _sampleUnits;
            _sum = rest;
            return (float)(mean * _volume / LevelOne);
        }

        private int StepsToChange()
        {
            int steps = Math.Min(_toneA.StepsLeft(_periodA), _toneB.StepsLeft(_periodB));
            steps = Math.Min(steps, _toneC.StepsLeft(_periodC));
            steps = Math.Min(steps, _noise.StepsLeft(_noiseSteps));
            return Math.Min(steps, _envelope.StepsLeft(_envelopeSteps));
        }

        private void AdvanceSources(long clocks)
        {
            long inStep = _clockInStep + clocks;
            int steps = (int)(inStep >> ClocksPerStepLog2);
            _clockInStep = (int)(inStep & (ClocksPerStep - 1));
            _toneA.Advance(steps, _periodA);
            _toneB.Advance(steps, _periodB);
            _toneC.Advance(steps, _periodC);
            _noise.Advance(steps, _noiseSteps);
            _envelope.Advance(steps, _envelopeSteps);
            UpdateLevel();
        }
    }
}
