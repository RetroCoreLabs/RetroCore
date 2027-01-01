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
    // The sound: three square waves, noise, the envelope, and the three outputs tied together as on the Atari ST.
    //
    // Everything in the chip moves on an eighth of the master clock, called a step here:
    //  - a tone has the frequency master / 16 TP (Yamaha page 5), so its square wave turns over every TP steps.
    //  - the noise has the frequency master / 16 NP (Yamaha page 6): a new noise bit every 2 NP steps.
    //  - the envelope repeats at master / 256 EP and has 32 levels (Yamaha page 7): a new level every EP steps.
    public sealed partial class YM2149
    {
        private const int ClocksPerStep = 8;

        // CLK on pin 22 is the board's 2 MHz clock, and SEL on pin 26 is left open (Drawing, sheet 2). Open means
        // high by its pull-up resistor, and then "the input clock is taken as the master clock" (Yamaha page 3).
        private const int DefaultClockHz = 2_000_000;
        private const int DefaultSampleRateHz = 44_100;

        private const int EnvelopeSteps = 32;
        private const byte UseEnvelope = 0x10;    // bit M of the level registers (Yamaha page 7)

        // The volts on the three outputs, which the board ties together (Drawing, sheet 2: pins 4, 3 and 38) and
        // loads with R24, 1 kilohm to ground (sheet 3). Yamaha gives two numbers for one output: "DC components of
        // approximately 2V" (page 8), and 0.96 to 1.35 V from silence to the highest level into 1 kilohm, "no
        // mixing" (page 9). The middle of the second is used.
        //
        // An output pulls the common wire up to the 5 V supply and the resistor pulls it down. An output that alone
        // makes V volts over 1 kilohm therefore conducts V / (5 - V) millisiemens, and three of them together give
        // 5 S / (1 + S) volts, where S is the sum. Two loud channels are so less than twice as loud as one. GI's
        // photo of three mixed tones (page 31, Fig. 13) shows the same: its levels stand at 1, 1.58 and 1.98 above
        // the lowest, and this sum gives 1, 1.59 and 1.98.
        private const double SupplyVolts = 5.0;
        private const double SilentVolts = 2.0;
        private const double LoudestSwingVolts = (0.96 + 1.35) / 2;

        // No document can say how many volts are a sample of 1.0. One channel at its highest level is a quarter of
        // full scale, so all three stay below half of it.
        private const float OneChannelSample = 0.25f;

        // The sample value for each combination of three 5-bit levels: A in bits 4-0, B in 9-5, C in 14-10.
        private static readonly float[] s_output = MakeOutputTable();

        // The sources of sound, which the AY-3-8910 has too.
        private readonly ToneGenerator[] _tones = new ToneGenerator[3];
        private readonly YM2149AtariOutput _board;
        private NoiseGenerator _noise;
        private EnvelopeGenerator _envelope = new EnvelopeGenerator(EnvelopeSteps);

        private int _clockHz = DefaultClockHz;
        private int _sampleRate = DefaultSampleRateHz;

        // The sample being made. A step lasts ClocksPerStep * _sampleRate units and a sample _clockHz units, both
        // whole numbers, so the samples never drift against the clock.
        private long _sampleUnits;
        private double _sampleSum;

        // What the last step played: the part of that step that belongs to the next sample has this level.
        private float _lastLevel;

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// The master clock in Hz: the clock on pin 22 while SEL is high. Values of 0 and less are ignored.
        /// </summary>
        public int PsgClockHz
        {
            get => _clockHz;
            set
            {
                if (value <= 0) return;
                _wake?.Invoke();
                _clockHz = value;
                DropSample();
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
            _wake?.Invoke();
            _sampleRate = hz;
            _board.SetSampleRate(hz);
            DropSample();
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _wake?.Invoke();
            SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <summary>
        /// Runs the chip for a number of samples and gives them for both sides, with the volume, pan and mute of
        /// <see cref="SoundState"/>.
        /// </summary>
        /// <remarks>
        /// This is the voltage on the chip's pins. The capacitors of the board work on the samples that go to the
        /// mixer (<see cref="YM2149AtariOutput"/>).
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
            float volume = SoundState.Enabled && !SoundState.Muted ? SoundState.Volume : 0f;
            float pan = SoundState.Pan;

            // The same rule as the mixer: panning to one side turns the other side down.
            float left = pan > 0f ? volume * (1f - pan) : volume;
            float right = pan < 0f ? volume * (1f + pan) : volume;

            for (int i = 0; i < length; i++)
            {
                float sample = NextSample();
                buffer[offset + (2 * i)] = sample * left;
                buffer[offset + (2 * i) + 1] = sample * right;
            }

            return length;
        }

        /// <summary>
        /// Works out the 32 levels of one output and what three of them give together.
        /// </summary>
        /// <returns>
        /// The table of the converter's levels.
        /// </returns>
        private static float[] MakeOutputTable()
        {
            // Yamaha page 8, Fig. 1, with the highest level as 1 V: 1, .841, .707, .595, .5 and so on, a quarter of
            // a factor 2 for each of the 32 steps. The figure reaches the zero line at step 0, and GI says of the
            // same code that "the all zeroes code is used to turn a channel off" (page 23).
            Span<double> conducts = stackalloc double[EnvelopeSteps];
            for (int level = 0; level < EnvelopeSteps; level++)
            {
                double part = level == 0 ? 0.0 : Math.Pow(2.0, (level - (EnvelopeSteps - 1)) / 4.0);
                double volts = SilentVolts + (LoudestSwingVolts * part);
                conducts[level] = volts / (SupplyVolts - volts);
            }

            double silence = Together(3 * conducts[0]);
            double scale = OneChannelSample / (Together((2 * conducts[0]) + conducts[EnvelopeSteps - 1]) - silence);
            float[] table = new float[EnvelopeSteps * EnvelopeSteps * EnvelopeSteps];
            for (int c = 0; c < EnvelopeSteps; c++)
            {
                for (int b = 0; b < EnvelopeSteps; b++)
                {
                    for (int a = 0; a < EnvelopeSteps; a++)
                    {
                        double sum = conducts[a] + conducts[b] + conducts[c];
                        table[(c << 10) | (b << 5) | a] = (float)((Together(sum) - silence) * scale);
                    }
                }
            }

            table[0] = 0f;    // exact silence, without the rounding of the sum
            return table;
        }

        private static double Together(double conductance) => SupplyVolts * conductance / (1.0 + conductance);

        private void ResetSound()
        {
            Array.Clear(_tones);
            _noise = default;
            StartEnvelope();
            DropSample();
        }

        private void DropSample()
        {
            _sampleUnits = 0;
            _sampleSum = 0.0;
            _lastLevel = 0f;
        }

        /// <summary>
        /// Starts the envelope at the beginning of its shape. Each write of register 13 does this.
        /// </summary>
        private void StartEnvelope() => _envelope.Start(_registers[EnvelopeShape]);

        /// <summary>
        /// Runs steps until a sample is full.
        /// </summary>
        /// <returns>
        /// The sample.
        /// </returns>
        private float NextSample()
        {
            // A rate above the step rate would need more than one sample from a step; the rest of the step is then
            // still waiting in _sampleUnits.
            float sample;
            while (!TakeSample(out sample)) Step();
            return sample;
        }

        /// <summary>
        /// Moves everything on by one step and adds what it plays to the sample being made.
        /// </summary>
        /// <remarks>
        /// A sample is the mean of the wave over the time the sample lasts, so a pulse shorter than a sample still
        /// counts for as long as it lasted.
        /// </remarks>
        private void Step()
        {
            for (int i = 0; i < 3; i++)
            {
                _tones[i].Advance(1, _registers[2 * i] | ((_registers[(2 * i) + 1] & 0x0F) << 8));
            }

            _noise.Advance(1, NoiseGenerator.StepsPerBit(_registers[NoisePeriod] & 0x1F));
            _envelope.Advance(1, _registers[EnvelopeFine] | (_registers[EnvelopeRough] << 8));

            _lastLevel = s_output[ChannelLevel(0) | (ChannelLevel(1) << 5) | (ChannelLevel(2) << 10)];
            long units = (long)ClocksPerStep * _sampleRate;
            _sampleUnits += units;
            _sampleSum += (double)_lastLevel * units;
        }

        /// <summary>
        /// Takes the sample being made if it is full.
        /// </summary>
        /// <param name="sample">
        /// The sample.
        /// </param>
        /// <returns>
        /// False when it needs more steps.
        /// </returns>
        private bool TakeSample(out float sample)
        {
            sample = 0f;
            if (_sampleUnits < _clockHz) return false;

            _sampleUnits -= _clockHz;
            double rest = (double)_lastLevel * _sampleUnits;
            sample = (float)((_sampleSum - rest) / _clockHz);
            _sampleSum = rest;
            return true;
        }

        /// <summary>
        /// The level one channel plays now, as one of the 32 of the converter.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 for A to 2 for C.
        /// </param>
        /// <returns>
        /// The level, 0 to 31.
        /// </returns>
        private int ChannelLevel(int channel)
        {
            // A 0 lets the tone or the noise through (Yamaha page 6). With both shut off the channel stays at its
            // level: "Disabling noise and tone does not turn off a channel. Turning a channel off can only be
            // accomplished by writing all zeroes into the corresponding Amplitude Control register" (GI page 21),
            // and GI's Fig. 9 shows the envelope played that way. Programs play recorded sound with it.
            int off = _registers[Mixer] >> channel;
            bool tone = (off & 0x01) != 0 || _tones[channel].Bit != 0;
            bool noise = (off & 0x08) != 0 || _noise.Bit != 0;
            if (!tone || !noise) return 0;

            byte level = _registers[LevelA + channel];
            if ((level & UseEnvelope) != 0) return _envelope.Level;

            // The 16 fixed levels are every second one of the 32: Yamaha's Fig. 1 has 15 at 1 V, 14 at .707, 13 at
            // .5 and 12 at .354 V.
            int four = level & 0x0F;
            return four == 0 ? 0 : (2 * four) + 1;
        }
    }
}
