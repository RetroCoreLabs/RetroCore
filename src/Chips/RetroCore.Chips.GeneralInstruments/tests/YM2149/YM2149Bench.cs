//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using Psg = RetroCore.Chips.GeneralInstruments.YM2149.YM2149;

namespace RetroCore.Chips.GeneralInstruments.Tests.YM2149
{
    /// <summary>
    /// Drives a YM2149 through its two ports and listens to it. Used by the sound tests; it is not a
    /// test.
    /// </summary>
    /// <remarks>
    /// The generators change at an eighth of the master clock at most (data sheet: the tone frequency
    /// is the clock divided by 16 times the period, so half a wave is 8 clocks times the period). With
    /// that as the sample rate every change is seen, one sample for each step.
    /// </remarks>
    internal sealed class YM2149Bench : ISoundMixer
    {
        /// <summary>
        /// The master clock, 2 MHz.
        /// </summary>
        public const int Clock = 2_000_000;

        /// <summary>
        /// One sample for each step of the generators.
        /// </summary>
        public const int StepRate = Clock / 8;

        /// <summary>
        /// Mixer register: nothing on (bits 0 to 5 are "off" when set).
        /// </summary>
        public const int AllOff = 0x3F;

        private const uint Base = 0xFF8800;

        /// <summary>
        /// The samples the chip sent to the sound mixer.
        /// </summary>
        public readonly List<float> Pushed = new List<float>();

        /// <summary>
        /// The chip under test.
        /// </summary>
        public Psg Chip { get; }

        /// <inheritdoc/>
        public int SampleRate { get; }

        public YM2149Bench(int sampleRate = StepRate)
        {
            SampleRate = sampleRate;
            Chip = new Psg(Base, 4, "PSG");
            Chip.Reset();
            Chip.SetSampleRate(sampleRate);
            Write(7, AllOff);
        }

        /// <summary>
        /// Writes a register.
        /// </summary>
        public void Write(int register, int value)
        {
            Chip.WriteByte(Base, (byte)register);
            Chip.WriteByte(Base + 2, (byte)value);
        }

        /// <summary>
        /// Sets the tone period of a channel (0 to 2).
        /// </summary>
        public void Tone(int channel, int period)
        {
            Write(channel * 2, period & 0xFF);
            Write((channel * 2) + 1, period >> 8);
        }

        /// <summary>
        /// Sets the level register of a channel (0 to 2).
        /// </summary>
        public void Level(int channel, int value)
        {
            Write(8 + channel, value);
        }

        /// <summary>
        /// The next samples of the chip, the left side.
        /// </summary>
        public float[] Listen(int count)
        {
            float[] stereo = new float[count * 2];
            Chip.Render(stereo, 0, count);
            float[] samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                samples[i] = stereo[i * 2];
            }

            return samples;
        }

        /// <summary>
        /// The highest of the next samples.
        /// </summary>
        public float Peak(int count)
        {
            float[] samples = Listen(count);
            float peak = 0;
            for (int i = 0; i < count; i++)
            {
                peak = Math.Max(peak, samples[i]);
            }

            return peak;
        }

        /// <summary>
        /// Connects the chip to this mixer and gives it so many clocks.
        /// </summary>
        public void RunClocks(int clocks)
        {
            if (Chip.SoundState.Mixer == null)
            {
                Chip.RegisterWithSoundMixer(this);
            }

            for (int i = 0; i < clocks; i++)
            {
                Chip.Tick();
            }
        }

        /// <inheritdoc/>
        public void PushSample(ISoundChip chip, float sample)
        {
            Pushed.Add(sample);
        }

        /// <inheritdoc/>
        public void Render(float[] outputBuffer, int offset, int frameCount)
        {
        }
    }
}
