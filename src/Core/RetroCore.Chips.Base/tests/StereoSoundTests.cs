//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>
    /// Chips with a left and a right output, output filters and the averaging of two sides, and that a
    /// chip with one output sounds as it did before those existed.
    /// </summary>
    [TestFixture]
    public class StereoSoundTests
    {
        [Test]
        public void StereoChip_KeepsItsSidesApart_InStepWithAMonoChip()
        {
            using SoundMixer mixer = new SoundMixer(44100, 16);
            FakeChip stereo = new FakeChip(true);
            FakeChip mono = new FakeChip(false);
            mixer.AddChip(stereo);
            mixer.AddChip(mono);
            for (int i = 1; i <= 4; i++)
            {
                mixer.PushSample(stereo, i * 0.125f, i * -0.0625f);
                mixer.PushSample(mono, 0.25f);
            }
            float[] output = new float[10];
            mixer.Render(output, 0, 5);

            // Nobody pushed the fifth sample: it is the first of the 128 steps the sound fades over.
            float faded = 0.75f * 127f / 128f;
            Assert.That(output, Is.EqualTo(new[] { 0.375f, 0.1875f, 0.5f, 0.125f, 0.625f, 0.0625f, 0.75f, 0f, faded, 0f }));
            Assert.That(mixer.BufferedSamples, Is.Zero);
        }

        [Test]
        public void StereoFrame_CountsOnce_SoTheHostPacesOnFrames()
        {
            using SoundMixer mixer = new SoundMixer(44100, 16, ringBufferCapacity: 9);
            FakeChip chip = new FakeChip(true);
            mixer.AddChip(chip);
            for (int i = 0; i < 10; i++) mixer.PushSample(chip, 0.5f, 1.5f);
            Assert.That(mixer.BufferedSamples, Is.EqualTo(8), "the ring holds one less than its size");
            Assert.That(mixer.OverrunCount, Is.EqualTo(2));
            Assert.That(mixer.ClippedSamples, Is.EqualTo(8));
            mixer.Render(new float[6], 0, 3);
            Assert.That(mixer.BufferedSamples, Is.EqualTo(5));
        }

        [TestCase(-1f, 0.5f, 0f)]
        [TestCase(0.5f, 0.25f, 0.25f)]
        public void Pan_OfAStereoChip_MakesTheOtherSideQuieter(float pan, float left, float right)
        {
            using SoundMixer mixer = new SoundMixer(44100, 16);
            FakeChip chip = new FakeChip(true);
            mixer.AddChip(chip);
            chip.SoundState.Pan = pan;
            mixer.PushSample(chip, 0.5f, 0.25f);
            float[] output = new float[2];
            mixer.Render(output, 0, 1);
            Assert.That(output, Is.EqualTo(new[] { left, right }));
        }

        [Test]
        public void Scope_ShowsTheMeanOfBothSides()
        {
            using SoundMixer mixer = new SoundMixer(44100, 16);
            FakeChip chip = new FakeChip(true);
            mixer.AddChip(chip);
            mixer.PushSample(chip, 0f, 0.5f);
            mixer.PushSample(chip, 0.25f, 0.75f);
            float[] picture = new float[3];
            Assert.That(mixer.PeekRecentSamples(chip, picture), Is.EqualTo(2));
            Assert.That(picture, Is.EqualTo(new[] { 0.25f, 0.5f, 0f }));
        }

        [Test]
        public void SidesFromAMonoChip_BecomeTheirMean()
        {
            using SoundMixer mixer = new SoundMixer(44100, 16);
            FakeChip chip = new FakeChip(false);
            mixer.AddChip(chip);
            mixer.PushSample(chip, 0.5f, 0.25f);
            float[] output = new float[2];
            mixer.Render(output, 0, 1);
            Assert.That(output, Is.EqualTo(new[] { 0.375f, 0.375f }));
        }

        [Test]
        public void MonoChip_GivesExactlySampleTimesVolumeTimesPan()
        {
            using SoundMixer mixer = new SoundMixer(44100, 16);
            FakeChip chip = new FakeChip(false);
            mixer.AddChip(chip);
            chip.SoundState.Volume = 0.7f;
            chip.SoundState.Pan = 0.3f;
            float[] samples = new float[1000];
            Random random = new Random(1);
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = (random.NextSingle() * 2f) - 1f;
                mixer.PushSample(chip, samples[i]);
            }
            float[] output = new float[samples.Length * 2];
            mixer.Render(output, 0, samples.Length);
            for (int i = 0; i < samples.Length; i++)
            {
                Assert.That(output[i * 2], Is.EqualTo(samples[i] * 0.7f * (1.0f - 0.3f)));
                Assert.That(output[(i * 2) + 1], Is.EqualTo(samples[i] * 0.7f * 1.0f));
            }
        }

        [Test]
        public void OutputFilter_SeesEachSampleOnce_ForStereoAndMono()
        {
            using SoundMixer mixer = new SoundMixer(44100, 16);
            FakeChip stereo = new FakeChip(true);
            FakeChip mono = new FakeChip(false);
            mixer.AddChip(stereo);
            mixer.AddChip(mono);
            HalfAndDouble filter = new HalfAndDouble();
            stereo.SoundState.OutputFilter = filter;
            mono.SoundState.OutputFilter = filter;
            mixer.PushSample(stereo, 0.5f, 0.125f);
            mixer.PushSample(mono, 0.25f);
            float[] output = new float[2];
            mixer.Render(output, 0, 1);
            Assert.That(output, Is.EqualTo(new[] { 0.25f + 0.125f, 0.25f + 0.125f }));
            Assert.That(filter.Calls, Is.EqualTo(2));
        }

        [Test]
        public void Resampler_AveragesTheTwoSidesOverTheSameSlice()
        {
            // Ten clocks a sample. The change after 13 clocks lies 3 clocks into the second sample.
            List<(float Left, float Right)> samples = new List<(float, float)>();
            AudioResampler resampler = new AudioResampler(1000, 100, (left, right) => samples.Add((left, right)));
            resampler.AdvanceTo(13, 1f, -1f);
            resampler.AdvanceTo(20, 0f, 1f);
            Assert.That(samples.Count, Is.EqualTo(2));
            Assert.That(samples[0], Is.EqualTo((1f, -1f)));
            Assert.That(samples[1].Left, Is.EqualTo(0.3f).Within(1e-6f));
            Assert.That(samples[1].Right, Is.EqualTo(0.4f).Within(1e-6f));
        }

        // Heights from the circuits' equations: first order 1 / sqrt(1 + f^2), second order
        // 1 / sqrt((1 - f^2)^2 + (f / Q)^2), high-pass f / sqrt(1 + f^2), f = tone / corner.
        [TestCase(100, 10_000, 0.99995, 0.0001)]
        [TestCase(1000, 1000, 0.70711, 0.0005)]
        [TestCase(2000, 1000, 0.4472, 0.004)]
        public void LowPass_HasTheHeightOfTheCircuit(int toneHz, double cornerHz, double expected, double within)
        {
            Assert.That(HeightOf(FilterStage.LowPass(cornerHz, 44100), toneHz), Is.EqualTo(expected).Within(within));
        }

        [TestCase(100, 1.0, 0.01)]
        [TestCase(1000, 0.66, 0.0005)]
        [TestCase(2000, 0.2346, 0.004)]
        public void SecondOrderLowPass_HasTheHeightOfTheCircuit(int toneHz, double expected, double within)
        {
            Assert.That(HeightOf(FilterStage.LowPass(1000, 0.66, 44100), toneHz), Is.EqualTo(expected).Within(within));
        }

        [TestCase(1000, 0.70711)]
        [TestCase(500, 0.4472)]
        public void HighPass_HasTheHeightOfTheCircuit(int toneHz, double expected)
        {
            Assert.That(HeightOf(FilterStage.HighPass(1000, 44100), toneHz), Is.EqualTo(expected).Within(0.001));
        }

        [Test]
        public void HighPass_LetsASteadyLevelFadeToNothing()
        {
            FilterStage filter = FilterStage.HighPass(5, 44100);
            double output = 0;
            for (int i = 0; i < 88_200; i++) output = filter.Next(1.0);
            Assert.That(output, Is.EqualTo(0).Within(1e-6));
        }

        [Test]
        public void Corner_AboveHalfTheSampleRate_IsRefused()
        {
            Assert.That(() => FilterStage.LowPass(22_050, 44100), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        private static double HeightOf(FilterStage filter, int toneHz)
        {
            double peak = 0;
            for (int i = 0; i < 88_200; i++)
            {
                double output = filter.Next(Math.Sin(2 * Math.PI * toneHz * i / 44100));
                if (i >= 44_100) peak = Math.Max(peak, Math.Abs(output));
            }
            return peak;
        }

        private sealed class HalfAndDouble : IStereoFilter
        {
            public int Calls { get; private set; }

            public void Process(ref float left, ref float right)
            {
                Calls++;
                left *= 0.5f;
                right *= 2f;
            }
        }

        private sealed class FakeChip : ISoundChip
        {
            public FakeChip(bool stereo)
            {
                SoundState = new SoundChipState { Stereo = stereo };
            }

            public SoundChipState SoundState { get; }

            public void SetSampleRate(int hz)
            {
            }

            public void Reset()
            {
            }

            public int Render(float[] buffer, int offset, int length) => 0;

            public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);
        }
    }
}
