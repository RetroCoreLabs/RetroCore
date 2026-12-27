//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// The mixer makes as many samples as the sound device takes, whatever speed the machine runs at.
    /// </summary>
    [TestFixture]
    public class SoundMixerSpeedTests
    {
        /// <summary>The device's samples a second.</summary>
        private const int Rate = 44100;

        /// <summary>The chip's tone at the rated speed, in hertz.</summary>
        private const double Tone = 441.0;

        /// <summary>Device samples made in each test: a tenth of a second.</summary>
        private const int DeviceSamples = Rate / 10;

        /// <summary>
        /// A tenth of a second of wall time gives a tenth of a second of samples, and the tone moves with
        /// the speed.
        /// </summary>
        /// <param name="speed">The machine's speed.</param>
        /// <param name="stereo">Whether the chip has two sides.</param>
        [TestCase(1.0, false)]
        [TestCase(2.0, false)]
        [TestCase(2.0, true)]
        [TestCase(0.5, false)]
        [TestCase(0.5, true)]
        [TestCase(1.37, false)]
        [TestCase(0.1, false)]
        [TestCase(10.0, false)]
        public void Samples_FitTheDevice_AndTheToneMovesWithTheSpeed(double speed, bool stereo)
        {
            using SoundMixer mixer = new SoundMixer(Rate, 128);
            ToneChip chip = new ToneChip(stereo);
            mixer.AddChip(chip);
            ((ISoundMixer)mixer).SetRunSpeed(speed);

            Push(mixer, chip, (int)Math.Round(DeviceSamples * speed), 0);

            Assert.That(mixer.BufferedSamples, Is.EqualTo(DeviceSamples).Within(1.0 + (1.0 / speed)), "samples for the device");

            float[] output = new float[DeviceSamples * 2];
            mixer.Render(output, 0, DeviceSamples);
            int side = stereo ? 1 : 0;
            int upward = 0;
            for (int i = 1; i < DeviceSamples; i++)
            {
                if (output[((i - 1) * 2) + side] < 0.0f && output[(i * 2) + side] >= 0.0f) upward++;
            }

            Assert.That(upward, Is.EqualTo(Tone * speed / 10.0).Within(1.0), "waves in a tenth of a second");
        }

        /// <summary>A change of speed makes no step in the wave.</summary>
        [Test]
        public void ChangeOfSpeed_MakesNoStep()
        {
            using SoundMixer mixer = new SoundMixer(Rate, 128);
            ToneChip chip = new ToneChip(false);
            mixer.AddChip(chip);
            double[] speeds = { 1.0, 0.8, 1.0, 1.25, 1.0 };
            int pushed = 0;
            for (int i = 0; i < speeds.Length; i++)
            {
                ((ISoundMixer)mixer).SetRunSpeed(speeds[i]);
                Push(mixer, chip, 777, pushed);
                pushed += 777;
            }

            int count = mixer.BufferedSamples;
            float[] output = new float[count * 2];
            mixer.Render(output, 0, count);

            // The steepest step of the tone at 1.25, and room for the part sample at a change.
            double steepest = 2.0 * Math.PI * Tone * 1.25 / Rate;
            for (int i = 1; i < count; i++)
            {
                double step = Math.Abs(output[i * 2] - output[(i - 1) * 2]);
                Assert.That(step, Is.LessThan(steepest * 2.0), "step at sample " + i);
            }
        }

        /// <summary>At the rated speed the chip's samples go through unchanged.</summary>
        [Test]
        public void RatedSpeed_ChangesNoSample()
        {
            using SoundMixer mixer = new SoundMixer(Rate, 128);
            ToneChip chip = new ToneChip(false);
            mixer.AddChip(chip);
            float[] given = { 0.25f, -0.5f, 0.125f, 0.75f };
            for (int i = 0; i < given.Length; i++) mixer.PushSample(chip, given[i]);

            float[] output = new float[given.Length * 2];
            mixer.Render(output, 0, given.Length);
            for (int i = 0; i < given.Length; i++) Assert.That(output[i * 2], Is.EqualTo(given[i]));
        }

        /// <summary>Hands the mixer a piece of the chip's tone.</summary>
        /// <param name="mixer">The mixer.</param>
        /// <param name="chip">The chip the samples come from.</param>
        /// <param name="count">How many samples.</param>
        /// <param name="first">The number of the first sample, so the tone goes on.</param>
        private static void Push(SoundMixer mixer, ToneChip chip, int count, int first)
        {
            for (int i = 0; i < count; i++)
            {
                float sample = (float)Math.Sin(2.0 * Math.PI * Tone * (first + i) / Rate);
                if (chip.SoundState.Stereo) mixer.PushSample(chip, 0.5f * sample, sample);
                else mixer.PushSample(chip, sample);
            }
        }

        /// <summary>A chip that only exists; the test pushes its samples.</summary>
        private sealed class ToneChip : ISoundChip
        {
            /// <summary>Creates the chip.</summary>
            /// <param name="stereo">Whether it has two sides.</param>
            public ToneChip(bool stereo)
            {
                SoundState = new SoundChipState { Stereo = stereo };
            }

            /// <inheritdoc/>
            public SoundChipState SoundState { get; }

            /// <inheritdoc/>
            public void SetSampleRate(int hz)
            {
            }

            /// <inheritdoc/>
            public void Reset()
            {
            }

            /// <inheritdoc/>
            public int Render(float[] buffer, int offset, int length) => 0;

            /// <inheritdoc/>
            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }
    }
}
