//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.GeneralInstruments.Tests
{
    /// <summary>
    /// Drives an AY-3-8910 through its addresses and listens to it. Used by the sound tests; it is not a test.
    /// </summary>
    /// <remarks>
    /// The sources of sound change every 8 clocks at most. With that as the sample rate each step is one sample.
    /// </remarks>
    internal sealed class AY38910Bench : ISoundMixer
    {
        /// <summary>
        /// The clock of the chip, 2 MHz.
        /// </summary>
        public const int Clock = 2_000_000;

        /// <summary>
        /// One sample for each step.
        /// </summary>
        public const int StepRate = Clock / 8;

        /// <summary>
        /// Register 7 with tone and noise off on all channels.
        /// </summary>
        public const int AllOff = 0x3F;

        /// <summary>
        /// The samples the chip sent to the mixer.
        /// </summary>
        public readonly List<float> Pushed = new List<float>();

        public AY38910Bench(int sampleRate = StepRate, AY38910ChipType type = AY38910ChipType.AY38910)
        {
            SampleRate = sampleRate;
            Chip = new AY38910(0, "PSG", 2 * Clock, sampleRate, 1f, type);
            Chip.RegisterWithSoundMixer(this);
            Write(7, AllOff);
        }

        /// <summary>
        /// The chip under test. One loud channel is a sample of 1.0.
        /// </summary>
        public AY38910 Chip { get; }

        /// <inheritdoc/>
        public int SampleRate { get; }

        /// <summary>
        /// Writes a register.
        /// </summary>
        public void Write(int register, int value)
        {
            Chip.Write(0, (byte)register);
            Chip.Write(1, (byte)value);
        }

        /// <summary>
        /// Reads a register the way a program does.
        /// </summary>
        public byte Read(int register)
        {
            Chip.Write(0, (byte)register);
            return Chip.Read(1);
        }

        /// <summary>
        /// Sets the 12-bit tone period of channel 0, 1 or 2.
        /// </summary>
        public void Tone(int channel, int period)
        {
            Write(2 * channel, period & 0xFF);
            Write((2 * channel) + 1, period >> 8);
        }

        /// <summary>
        /// Runs the chip one clock at a time and gives the samples of that time.
        /// </summary>
        public float[] Listen(int samples)
        {
            Pushed.Clear();
            while (Pushed.Count < samples) Chip.Tick();
            return Pushed.ToArray();
        }

        /// <summary>
        /// The same without the mixer and the single clocks, for long times.
        /// </summary>
        public float[] ListenFast(int samples)
        {
            float[] pairs = new float[2 * samples];
            Chip.Render(pairs, 0, samples);
            float[] left = new float[samples];
            for (int i = 0; i < samples; i++) left[i] = pairs[2 * i];
            return left;
        }

        /// <inheritdoc/>
        public void PushSample(ISoundChip chip, float sample) => Pushed.Add(sample);

        /// <inheritdoc/>
        public void Render(float[] outputBuffer, int offset, int frameCount)
        {
        }
    }
}
