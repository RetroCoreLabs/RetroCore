//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests.YM2149
{
    /// <summary>
    /// The levels of the YM2149: the 16 fixed ones, the 32 steps of the envelope, and three channels
    /// together.
    /// </summary>
    /// <remarks>
    /// Source: Yamaha, YM2149 data sheet, "D-A Convertor", figure "Output level of DA convertor". With
    /// the highest level as 1 the figure gives the steps 1, .841, .707, .595, .5, .42, .354, .297, .25,
    /// .21, .177, .149, .125 (four steps to one half), and shows that the fixed level n is as high
    /// as step 2n + 1 of the envelope.
    /// </remarks>
    [TestFixture]
    public class YM2149LevelTests
    {
        private static readonly double[] FigureLevels = { 1, .841, .707, .595, .5, .42, .354, .297, .25, .21, .177, .149, .125 };

        /// <summary>
        /// The level of an envelope step, 31 the highest: the figure's number, and below those four steps to
        /// one half. Step 0 is no sound.
        /// </summary>
        private static double StepLevel(int step)
        {
            if (step == 0)
            {
                return 0;
            }

            int below = 31 - step;
            return below < FigureLevels.Length ? FigureLevels[below] : Math.Pow(2, -below / 4.0);
        }

        /// <summary>The peak of a tone on one channel at a level.</summary>
        private static double TonePeak(int channel, int level)
        {
            YM2149Bench bench = new YM2149Bench();
            bench.Tone(channel, 20);
            bench.Write(7, YM2149Bench.AllOff & ~(1 << channel));
            bench.Level(channel, level);
            return bench.Peak(100);
        }

        /// <summary>
        /// The fixed levels 0 and 2 to 15, on every channel, against the highest one.
        /// </summary>
        [Test]
        public void FixedLevels([Values(0, 1, 2)] int channel, [Values(0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15)] int level)
        {
            double ratio = TonePeak(channel, level) / TonePeak(channel, 15);
            double expected = level == 0 ? 0 : StepLevel((2 * level) + 1);
            Assert.That(ratio, Is.EqualTo(expected).Within(0.002));
            Assert.That(ratio, Is.EqualTo(expected).Within(1).Percent, "small levels too");
        }

        /// <summary>
        /// The 32 steps of the envelope, going up, against the highest one, which is as high as the fixed
        /// level 15.
        /// </summary>
        [Test]
        public void EnvelopeSteps([Values(0, 1, 2)] int channel)
        {
            const int Period = 100;
            YM2149Bench bench = new YM2149Bench();
            bench.Tone(channel, 1);
            bench.Write(7, YM2149Bench.AllOff & ~(1 << channel));
            bench.Level(channel, 0x10);
            bench.Write(11, Period);
            bench.Write(13, 0x0D); // up once, then hold
            double highest = TonePeak(channel, 15);
            for (int step = 0; step < 32; step++)
            {
                bench.Listen(Period / 4);
                double ratio = bench.Peak(Period / 2) / highest;
                bench.Listen(Period / 4);
                Assert.That(ratio, Is.EqualTo(StepLevel(step)).Within(0.002), "step " + step);
                Assert.That(ratio, Is.EqualTo(StepLevel(step)).Within(1).Percent, "step " + step + ", small levels too");
            }
        }

        /// <summary>
        /// Bit 4 of a level register gives the channel to the envelope; the lower four bits have no effect
        /// then.
        /// </summary>
        [Test]
        public void EnvelopeMode_IgnoresTheFixedLevel([Range(0, 15)] int fixedLevel)
        {
            YM2149Bench bench = new YM2149Bench();
            bench.Tone(0, 1);
            bench.Write(7, 0x3E);
            bench.Level(0, 0x10 | fixedLevel);
            bench.Write(11, 1);
            bench.Write(13, 0x0D);
            bench.Listen(64);
            Assert.That(bench.Peak(100), Is.EqualTo(TonePeak(0, 15)).Within(1e-6), "the held top of the envelope");
        }

        // ---- Three channels ----------------------------------------------------------------

        /// <summary>The level with all three channels sounding steadily at these fixed levels.</summary>
        private static double Together(int a, int b, int c)
        {
            YM2149Bench bench = new YM2149Bench();
            int[] levels = { a, b, c };
            int mixer = YM2149Bench.AllOff;
            for (int channel = 0; channel < 3; channel++)
            {
                bench.Tone(channel, 20);
                bench.Level(channel, levels[channel]);
                mixer &= ~(1 << channel);
            }

            bench.Write(7, mixer);
            return bench.Peak(100);
        }

        /// <summary>
        /// Every mix of the 16 levels on three channels in step: never above 1, so nothing is cut off; at
        /// least as loud as the loudest channel alone; and at most their sum.
        /// </summary>
        /// <remarks>
        /// The computer ties the three outputs together, so they add up to less than their sum. By how much
        /// is not in the data sheet.
        /// </remarks>
        [Test]
        public void ThreeChannels_AddUpWithoutClipping()
        {
            double[] alone = new double[16];
            for (int level = 0; level < 16; level++)
            {
                alone[level] = Together(level, 0, 0);
            }

            for (int a = 0; a < 16; a++)
            {
                for (int b = 0; b <= a; b++)
                {
                    for (int c = 0; c <= b; c++)
                    {
                        double level = Together(a, b, c);
                        string what = "levels " + a + ", " + b + ", " + c;
                        Assert.That(level, Is.LessThanOrEqualTo(1.0), what + ": the top");
                        Assert.That(level, Is.GreaterThanOrEqualTo(alone[a] - 1e-6), what + ": the loudest alone");
                        Assert.That(level, Is.LessThanOrEqualTo(alone[a] + alone[b] + alone[c] + 1e-6), what + ": the sum");
                        if (c > 0)
                        {
                            Assert.That(level, Is.GreaterThan(Together(a, b, c - 1)), what + ": one step more is louder");
                        }
                    }
                }
            }
        }

        /// <summary>The three channels count the same: the order of the levels does not matter.</summary>
        [TestCase(15, 9, 3)]
        [TestCase(12, 12, 0)]
        [TestCase(7, 0, 0)]
        [TestCase(14, 13, 2)]
        public void ThreeChannels_CountTheSame(int a, int b, int c)
        {
            double level = Together(a, b, c);
            Assert.That(Together(a, c, b), Is.EqualTo(level).Within(1e-6));
            Assert.That(Together(b, a, c), Is.EqualTo(level).Within(1e-6));
            Assert.That(Together(b, c, a), Is.EqualTo(level).Within(1e-6));
            Assert.That(Together(c, a, b), Is.EqualTo(level).Within(1e-6));
            Assert.That(Together(c, b, a), Is.EqualTo(level).Within(1e-6));
        }
    }
}
