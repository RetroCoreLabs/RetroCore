//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests.YM2149
{
    /// <summary>
    /// The generators of the YM2149, listened to step by step: tones, noise, the mixer bits, and the
    /// ten envelope shapes.
    /// </summary>
    /// <remarks>
    /// Source: Yamaha, YM2149 data sheet, "Description of functions", 1 (1) to (6). One sample is 8
    /// master clocks here.
    /// </remarks>
    [TestFixture]
    public class YM2149GeneratorTests
    {
        private static bool[] Highs(float[] samples)
        {
            bool[] highs = new bool[samples.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                highs[i] = samples[i] > 0.01f;
            }

            return highs;
        }

        /// <summary>
        /// The places where the output changes.
        /// </summary>
        private static List<int> Changes(bool[] highs)
        {
            List<int> changes = new List<int>();
            for (int i = 1; i < highs.Length; i++)
            {
                if (highs[i] != highs[i - 1])
                {
                    changes.Add(i);
                }
            }

            return changes;
        }

        /// <summary>
        /// A bench with one channel at the top level and these mixer bits on (a 1 is on).
        /// </summary>
        private static YM2149Bench Bench(int channel, int on)
        {
            YM2149Bench bench = new YM2149Bench();
            bench.Level(channel, 15);
            bench.Write(7, YM2149Bench.AllOff & ~on);
            return bench;
        }

        // ---- Tones -------------------------------------------------------------------------

        /// <summary>
        /// (1): the frequency is the clock divided by 16 times the 12-bit period: half a wave of period P
        /// is 8 P clocks, high and low the same.
        /// </summary>
        [Test]
        public void Tone_HalfAWaveIsThePeriod([Values(0, 1, 2)] int channel, [Values(1, 2, 3, 255, 256, 2748, 4095)] int period)
        {
            YM2149Bench bench = Bench(channel, 1 << channel);
            bench.Tone(channel, period);
            List<int> changes = Changes(Highs(bench.Listen((period * 6) + 2)));
            Assert.That(changes.Count, Is.GreaterThanOrEqualTo(5), "changes");
            for (int i = 1; i < changes.Count; i++)
            {
                Assert.That(changes[i] - changes[i - 1], Is.EqualTo(period), "half wave " + i);
            }
        }

        /// <summary>
        /// The upper four bits of the rough period are not used.
        /// </summary>
        [Test]
        public void Tone_PeriodHasTwelveBits()
        {
            YM2149Bench bench = Bench(0, 1);
            bench.Write(0, 0x10);
            bench.Write(1, 0xF1);
            List<int> changes = Changes(Highs(bench.Listen(0x110 * 4)));
            Assert.That(changes[1] - changes[0], Is.EqualTo(0x110));
        }

        // ---- Noise -------------------------------------------------------------------------

        /// <summary>
        /// One value of the noise for each of its steps, with period 1.
        /// </summary>
        private static bool[] NoiseValues(int channel, int count)
        {
            YM2149Bench bench = Bench(channel, 8 << channel);
            bench.Write(6, 1);
            bool[] highs = Highs(bench.Listen((count * 2) + 2));
            int first = Changes(highs)[0] & 1; // a value lasts two samples; start on one of its edges
            bool[] values = new bool[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = highs[first + (i * 2)];
                Assert.That(highs[first + (i * 2) + 1], Is.EqualTo(values[i]), "both halves of value " + i);
            }

            return values;
        }

        /// <summary>
        /// (2): the noise frequency is the clock divided by 16 times the 5-bit period: a new value comes
        /// every 16 NP clocks, so the output changes only at whole steps of that, and does so at single
        /// steps too.
        /// </summary>
        [Test]
        public void Noise_StepIsThePeriod([Range(1, 31)] int period, [Values(0x00, 0xE0)] int unusedBits)
        {
            YM2149Bench bench = Bench(0, 8);
            bench.Write(6, period | unusedBits);
            int step = 2 * period;
            List<int> changes = Changes(Highs(bench.Listen(step * 200)));
            Assert.That(changes.Count, Is.GreaterThan(40), "changes in 200 steps");
            bool hasSingleStep = false;
            for (int i = 1; i < changes.Count; i++)
            {
                int length = changes[i] - changes[i - 1];
                Assert.That(length % step, Is.EqualTo(0), "length " + length + " at change " + i);
                hasSingleStep |= length == step;
            }

            Assert.That(hasSingleStep, Is.True, "a value that lasts one step");
        }

        /// <summary>
        /// The noise comes from a shift register of 17 bits: each value is given by those 17 and 14 values
        /// before it, the exclusive or of the two, or always its opposite. The sequence repeats after
        /// 131071 values, and not before.
        /// </summary>
        /// <remarks>
        /// The data sheet says "pseudo-random waveforms" and no more. The register was worked out from
        /// recordings of the same sound generator in the MSX turbo R by Maarten ter Huurne ("PSG noise
        /// generator algorithm", MSX mailing list): 17 bits, the bit shifted in is the complement of the
        /// exclusive or of bits 0 and 3, the bit shifted out is the output, period 2^17 - 1. No recording
        /// of a YM2149 was found, so this test takes the sequence either way up, and does not say where
        /// in the sequence the chip starts.
        /// </remarks>
        [Test]
        public void Noise_IsTheSequenceOfA17BitRegister()
        {
            const int Period = 131071;
            bool[] values = NoiseValues(0, Period + 200);
            bool isComplement = values[17] == (values[0] == values[3]);
            for (int i = 0; i + 17 < values.Length; i++)
            {
                bool exclusiveOr = values[i] != values[i + 3];
                Assert.That(values[i + 17], Is.EqualTo(isComplement ? !exclusiveOr : exclusiveOr), "value " + (i + 17));
            }

            int highs = 0;
            for (int i = 0; i < Period; i++)
            {
                highs += values[i] ? 1 : 0;
            }

            for (int i = 0; i < 200; i++)
            {
                Assert.That(values[Period + i], Is.EqualTo(values[i]), "value " + i + " one period later");
            }

            // 131071 is a prime number: a sequence that repeats after it and is not constant has no
            // shorter period.
            Assert.That(highs, Is.EqualTo(isComplement ? 65535 : 65536), "high values in a period");
        }

        /// <summary>
        /// There is one noise generator for the three channels.
        /// </summary>
        [Test]
        public void Noise_IsTheSameOnEveryChannel()
        {
            bool[] first = NoiseValues(0, 2000);
            Assert.That(NoiseValues(1, 2000), Is.EqualTo(first), "channel B");
            Assert.That(NoiseValues(2, 2000), Is.EqualTo(first), "channel C");
        }

        // ---- Mixer -------------------------------------------------------------------------

        /// <summary>
        /// (3): bits 0 to 2 of register 7 are the tones of the three channels, bits 3 to 5 the noise, on
        /// when 0. With both on the output is high where both are; with both off nothing is heard: the
        /// output does not change.
        /// </summary>
        [Test]
        public void Mixer_EveryBitOnEveryChannel([Values(0, 1, 2)] int channel)
        {
            const int Count = 3000;
            bool[][] heard = new bool[4][];
            for (int on = 0; on < 4; on++)
            {
                // The bits of the other two channels are the opposite, at level 0: they must not matter.
                int own = ((on & 1) << channel) | ((on >> 1) << (channel + 3));
                int others = (on == 0 ? 0x3F : 0) & ~(0x09 << channel);
                YM2149Bench bench = Bench(channel, own | others);
                bench.Tone(channel, 7);
                bench.Write(6, 5);
                heard[on] = Highs(bench.Listen(Count));
            }

            Assert.That(Changes(heard[0]).Count, Is.EqualTo(0), "both off");
            Assert.That(Changes(heard[1])[1] - Changes(heard[1])[0], Is.EqualTo(7), "tone only");
            Assert.That(Changes(heard[2])[0] % 10, Is.EqualTo(Changes(heard[2])[1] % 10), "noise only");
            for (int i = 0; i < Count; i++)
            {
                Assert.That(heard[3][i], Is.EqualTo(heard[1][i] && heard[2][i]), "both on, sample " + i);
            }
        }

        // ---- Envelope ----------------------------------------------------------------------

        /// <summary>
        /// The step (0 to 31) of a shape after so many steps, from Table 4 of the data sheet.
        /// </summary>
        private static int ShapeStep(int shape, int steps)
        {
            int cycle = steps / 32;
            int down = 31 - (steps % 32);
            int up = steps % 32;
            switch (shape)
            {
                case 0x0: case 0x1: case 0x2: case 0x3: case 0x9:
                    return cycle == 0 ? down : 0;
                case 0x4: case 0x5: case 0x6: case 0x7: case 0xF:
                    return cycle == 0 ? up : 0;
                case 0x8:
                    return down;
                case 0xA:
                    return (cycle & 1) == 0 ? down : up;
                case 0xB:
                    return cycle == 0 ? down : 31;
                case 0xC:
                    return up;
                case 0xD:
                    return cycle == 0 ? up : 31;
                default:
                    return (cycle & 1) == 0 ? up : down;
            }
        }

        /// <summary>
        /// The peak of channel A at each envelope step, found by going up once.
        /// </summary>
        private static float[] StepPeaks()
        {
            YM2149Bench bench = EnvelopeBench(8, 0x0D);
            float[] peaks = new float[32];
            for (int step = 0; step < 32; step++)
            {
                bench.Listen(2);
                peaks[step] = bench.Peak(4);
                bench.Listen(2);
            }

            return peaks;
        }

        private static YM2149Bench EnvelopeBench(int period, int shape)
        {
            YM2149Bench bench = Bench(0, 1);
            bench.Tone(0, 1);
            bench.Level(0, 0x10);
            bench.Write(11, period & 0xFF);
            bench.Write(12, period >> 8);
            bench.Write(13, shape);
            return bench;
        }

        /// <summary>
        /// (6), Table 4: all 16 values of the shape register over five cycles, step by step; bits 4 to 7
        /// have no effect.
        /// </summary>
        [Test]
        public void Envelope_EveryShape([Range(0, 15)] int shape, [Values(0x00, 0xF0)] int unusedBits)
        {
            float[] peaks = StepPeaks();
            YM2149Bench bench = EnvelopeBench(8, shape | unusedBits);
            for (int step = 0; step < 32 * 5; step++)
            {
                bench.Listen(2);
                float peak = bench.Peak(4);
                bench.Listen(2);
                Assert.That(peak, Is.EqualTo(peaks[ShapeStep(shape, step)]).Within(1e-6), "after " + step + " steps");
            }
        }

        /// <summary>
        /// (5): the envelope repeats at the clock divided by 256 times its 16-bit period, so a cycle of 32
        /// steps is 32 times the period in samples of 8 clocks: here from one jump of a rising shape to
        /// the next.
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(0xFF)]
        [TestCase(0x100)]
        [TestCase(0x1234)]
        public void Envelope_PeriodHasSixteenBits(int period)
        {
            YM2149Bench bench = EnvelopeBench(period, 0x0C);
            bench.Write(7, YM2149Bench.AllOff); // a steady output at the level of the envelope
            float[] samples = bench.Listen((32 * period * 3) + 4);
            List<int> jumps = new List<int>();
            for (int i = 1; i < samples.Length; i++)
            {
                if (samples[i] < samples[i - 1])
                {
                    jumps.Add(i);
                }
            }

            Assert.That(jumps.Count, Is.EqualTo(3), "jumps");
            Assert.That(jumps[1] - jumps[0], Is.EqualTo(32 * period), "first cycle");
            Assert.That(jumps[2] - jumps[1], Is.EqualTo(32 * period), "second cycle");
        }
    }
}
