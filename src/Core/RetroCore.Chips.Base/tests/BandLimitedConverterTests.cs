//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Base.Tests
{
    /// <summary>What <see cref="BandLimitedConverter"/> keeps and what it takes out.</summary>
    [TestFixture]
    public class BandLimitedConverterTests
    {
        // A C64 sound chip read every fourth clock, and a sound device.
        private const double InputHz = 985248 / 4.0;
        private const double OutputHz = 44100;

        /// <summary>A tone below 18 kHz comes through at its own height.</summary>
        /// <param name="tone">The tone in Hz.</param>
        [TestCase(100)]
        [TestCase(5000)]
        [TestCase(18000)]
        public void ToneInTheRange_KeepsItsHeight(double tone)
        {
            Assert.That(HeightAfter(tone, tone), Is.EqualTo(1).Within(0.001));
        }

        /// <summary>A tone that would fold back below 18 kHz is gone: 80 dB is a ten thousandth.</summary>
        /// <param name="tone">The tone in Hz.</param>
        [TestCase(26200)]
        [TestCase(43100)]
        [TestCase(60000)]
        [TestCase(120000)]
        public void ToneAboveTheRange_DoesNotFoldBack(double tone)
        {
            double folded = Math.Abs(tone - (Math.Round(tone / OutputHz) * OutputHz));
            Assert.That(HeightAfter(tone, folded), Is.LessThan(0.0001));
        }

        /// <summary>The number of samples follows the two rates, also when they do not divide.</summary>
        [Test]
        public void Samples_ComeAtTheOutputRate()
        {
            BandLimitedConverter converter = new BandLimitedConverter(InputHz, OutputHz, 1);
            int samples = 0;
            for (int i = 0; i < (int)InputHz * 10; i++)
            {
                converter.Put(0, 0);
                samples += converter.Advance() ? 1 : 0;
            }
            Assert.That(samples, Is.EqualTo(441000).Within(1));
        }

        /// <summary>The lanes do not mix, and a steady level comes out exactly as high.</summary>
        [Test]
        public void Lanes_AreApart()
        {
            BandLimitedConverter converter = new BandLimitedConverter(InputHz, OutputHz, 2);
            bool ready = false;
            for (int i = 0; i < 1000 || !ready; i++)
            {
                converter.Put(0, 0.25f);
                converter.Put(1, -0.5f);
                ready = converter.Advance();
            }
            Assert.That(converter.Output(0), Is.EqualTo(0.25f).Within(1e-6f));
            Assert.That(converter.Output(1), Is.EqualTo(-0.5f).Within(1e-6f));
        }

        /// <summary>After a reset nothing is left of what came before, and it says rightly when a sample is due.</summary>
        [Test]
        public void Reset_MakesItLikeNew()
        {
            BandLimitedConverter used = new BandLimitedConverter(InputHz, OutputHz, 1);
            for (int i = 0; i < 1003; i++)
            {
                used.Put(0, 1);
                used.Advance();
            }
            used.Reset();

            BandLimitedConverter fresh = new BandLimitedConverter(InputHz, OutputHz, 1);
            for (int i = 0; i < 1000; i++)
            {
                float value = (float)Math.Sin(i * 0.1);
                used.Put(0, value);
                fresh.Put(0, value);
                bool due = fresh.InputsUntilOutput == 1;
                Assert.That(fresh.Advance(), Is.EqualTo(due));
                Assert.That(used.Advance(), Is.EqualTo(due));
                if (due)
                {
                    Assert.That(used.Output(0), Is.EqualTo(fresh.Output(0)));
                }
            }
        }

        /// <summary>With equal rates every input comes out as it went in, only later.</summary>
        [Test]
        public void EqualRates_ChangeNothing()
        {
            BandLimitedConverter converter = new BandLimitedConverter(48000, 48000, 1);
            float[] sent = new float[300];
            int late = -1;
            for (int i = 0; i < sent.Length; i++)
            {
                sent[i] = (float)Math.Sin(i * i);
                converter.Put(0, sent[i]);
                Assert.That(converter.Advance(), Is.True);
                float got = converter.Output(0);
                Assert.That(converter.AdvanceOutput(), Is.False);
                if (i < 64) continue;
                if (late < 0) late = Array.FindIndex(sent, value => Math.Abs(value - got) < 1e-6f) is int at ? i - at : 0;
                Assert.That(got, Is.EqualTo(sent[i - late]).Within(1e-6), $"input {i}");
            }
        }

        /// <summary>More samples can go out than come in: their number is right and a steady level stays.</summary>
        [Test]
        public void MoreOutputsThanInputs_KeepTheirNumber()
        {
            BandLimitedConverter converter = new BandLimitedConverter(8000, 44100, 1);
            int count = 0;
            float last = 0;
            for (int i = 0; i < 8000; i++)
            {
                converter.Put(0, 0.5f);
                bool due = converter.Advance();
                while (due)
                {
                    last = converter.Output(0);
                    count++;
                    due = converter.AdvanceOutput();
                }
            }
            Assert.That(count, Is.EqualTo(44100).Within(1));
            Assert.That(last, Is.EqualTo(0.5f).Within(1e-5));
        }

        // Sends a tone of height 1 in and measures how high another tone comes out.
        private static double HeightAfter(double toneIn, double toneOut)
        {
            const int Count = 8000;
            BandLimitedConverter converter = new BandLimitedConverter(InputHz, OutputHz, 1);
            double real = 0;
            double imaginary = 0;
            double windows = 0;
            int sample = -200;      // the first ones hold the start of the tone
            for (long i = 0; sample < Count; i++)
            {
                converter.Put(0, (float)Math.Sin(2 * Math.PI * toneIn * i / InputHz));
                if (!converter.Advance())
                {
                    continue;
                }
                if (sample >= 0)
                {
                    double window = 0.5 - (0.5 * Math.Cos(2 * Math.PI * sample / Count));
                    double value = converter.Output(0) * window;
                    real += value * Math.Cos(2 * Math.PI * toneOut * sample / OutputHz);
                    imaginary += value * Math.Sin(2 * Math.PI * toneOut * sample / OutputHz);
                    windows += window;
                }
                sample++;
            }
            return 2 * Math.Sqrt((real * real) + (imaginary * imaginary)) / windows;
        }
    }
}
