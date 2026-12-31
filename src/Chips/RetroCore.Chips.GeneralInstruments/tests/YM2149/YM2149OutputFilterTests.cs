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
    /// What reaches the sound mixer of the computer: the sample rate, the filter that takes the steady
    /// part away and the filter that softens the edges, measured on steps and test tones.
    /// </summary>
    /// <remarks>
    /// The filters belong to the sound output of the Atari ST, not to the chip. The corner frequencies are
    /// worked out from its circuit diagram C100166: 100 microfarad with 3.9 kilohm below (0.4 Hz), and
    /// 0.1 microfarad above, with 759 ohm in silence (2.1 kHz) and 619 ohm with one channel at full level
    /// (2.6 kHz; the output of the chip taken as a resistor to 5 V that gives 1.15 V at 1 kilohm).
    /// </remarks>
    [TestFixture]
    public class YM2149OutputFilterTests
    {
        private const int Clock = YM2149Bench.Clock;
        private const double LowCorner = 0.405;
        private const double RisingCorner = 2572;
        private const double FallingCorner = 2097;

        /// <summary>One sample goes to the mixer for each 1 / rate of a second, no more and no less.</summary>
        [TestCase(44100)]
        [TestCase(48000)]
        [TestCase(8000)]
        [TestCase(250000)]
        public void SamplesArriveAtTheRate(int rate)
        {
            YM2149Bench bench = new YM2149Bench(rate);
            bench.RunClocks(Clock);
            Assert.That(bench.Pushed.Count, Is.EqualTo(rate).Within(1));
        }

        /// <summary>
        /// A steady output dies away: after the time constant of the lower corner it is down to 37 per
        /// cent, after two to 13.5, and after six seconds it is gone.
        /// </summary>
        [TestCase(44100)]
        [TestCase(48000)]
        public void SteadyLevel_DiesAway(int rate)
        {
            YM2149Bench bench = new YM2149Bench(rate);
            bench.Level(0, 15);
            bench.RunClocks(6 * Clock);
            double start = 0;
            for (int i = 0; i < rate / 100; i++)
            {
                start = Math.Max(start, bench.Pushed[i]);
            }

            int constant = (int)(rate / (2 * Math.PI * LowCorner));
            Assert.That(start, Is.GreaterThan(0.1), "the start is heard");
            Assert.That(bench.Pushed[constant] / start, Is.EqualTo(Math.Exp(-1)).Within(0.03), "after one time constant");
            Assert.That(bench.Pushed[2 * constant] / start, Is.EqualTo(Math.Exp(-2)).Within(0.03), "after two");
            Assert.That(bench.Pushed[^1], Is.EqualTo(0).Within(1e-5), "after six seconds");
        }

        /// <summary>
        /// A tone has no steady part left after four seconds: its average over whole waves is 0, though the
        /// chip's own output is never below 0.
        /// </summary>
        [TestCase(125)]
        [TestCase(250)]
        [TestCase(1250)]
        public void Tone_IsCentredOnZero(int period)
        {
            YM2149Bench bench = new YM2149Bench(50000);
            bench.Tone(0, period);
            bench.Level(0, 15);
            bench.Write(7, 0x3E);
            bench.RunClocks(4 * Clock);
            bench.Pushed.Clear();
            bench.RunClocks(16 * period * 100);
            double sum = 0;
            float highest = 0;
            float lowest = 0;
            for (int i = 0; i < bench.Pushed.Count; i++)
            {
                sum += bench.Pushed[i];
                highest = Math.Max(highest, bench.Pushed[i]);
                lowest = Math.Min(lowest, bench.Pushed[i]);
            }

            Assert.That(sum / bench.Pushed.Count, Is.EqualTo(0).Within(0.0005), "average");
            Assert.That(highest, Is.GreaterThan(0.05f), "above");
            Assert.That(lowest, Is.LessThan(-0.05f), "below");
        }

        /// <summary>
        /// The edges of a slow square wave: a rising one gets to 63 per cent in the time constant of the
        /// higher corner, a falling one in that of the lower.
        /// </summary>
        [Test]
        public void Edges_RiseFasterThanTheyFall()
        {
            const int Rate = YM2149Bench.StepRate; // 4 microseconds a sample
            const int Period = 250;
            YM2149Bench bench = new YM2149Bench(Rate);
            bench.Tone(0, Period);
            bench.Level(0, 15);
            bench.Write(7, 0x3E);
            bench.RunClocks(Clock);
            bench.Pushed.Clear();
            bench.RunClocks(16 * Period * 2);

            int rise = TimeTo63Percent(bench, Period, true);
            int fall = TimeTo63Percent(bench, Period, false);
            Assert.That(rise, Is.EqualTo(Rate / (2 * Math.PI * RisingCorner)).Within(1.5), "samples to rise");
            Assert.That(fall, Is.EqualTo(Rate / (2 * Math.PI * FallingCorner)).Within(1.5), "samples to fall");
        }

        /// <summary>Samples from the start of an edge until it has gone 63 per cent of its way.</summary>
        private static int TimeTo63Percent(YM2149Bench bench, int period, bool isRising)
        {
            int sign = isRising ? 1 : -1;
            int start = 1;
            while ((bench.Pushed[start] - bench.Pushed[start - 1]) * sign < 0.005f)
            {
                start++;
            }

            float from = bench.Pushed[start - 1];
            float to = bench.Pushed[start + (period * 3 / 4)];
            int time = 0;
            while ((bench.Pushed[start + time] - from) * sign < 0.632f * (to - from) * sign)
            {
                time++;
            }

            return time + 1;
        }

        /// <summary>
        /// Test tones get weaker the higher they are: from top to bottom, next to a tone of 500 Hz.
        /// </summary>
        [Test]
        public void HighTones_AreWeaker()
        {
            int[] periods = { 250, 63, 25, 12, 8 }; // 500 Hz, 2, 5, 10.4 and 15.6 kHz
            double last = double.MaxValue;
            double first = 0;
            for (int i = 0; i < periods.Length; i++)
            {
                double swing = Swing(periods[i]);
                if (i == 0)
                {
                    first = swing;
                }

                Assert.That(swing, Is.LessThan(last), "period " + periods[i]);
                last = swing;
            }

            Assert.That(last / first, Is.LessThan(0.5), "the highest next to the lowest");
            Assert.That(last / first, Is.GreaterThan(0.05), "and still heard");
        }

        private static double Swing(int period)
        {
            YM2149Bench bench = new YM2149Bench();
            bench.Tone(0, period);
            bench.Level(0, 15);
            bench.Write(7, 0x3E);
            bench.RunClocks(Clock / 2);
            bench.Pushed.Clear();
            bench.RunClocks(16 * period * 4);
            float highest = float.MinValue;
            float lowest = float.MaxValue;
            for (int i = 0; i < bench.Pushed.Count; i++)
            {
                highest = Math.Max(highest, bench.Pushed[i]);
                lowest = Math.Min(lowest, bench.Pushed[i]);
            }

            return highest - lowest;
        }

        /// <summary>
        /// Three channels at the top level stay between -1 and 1 at the mixer, whatever they play.
        /// </summary>
        [Test]
        public void Output_IsNeverCutOff()
        {
            YM2149Bench bench = new YM2149Bench(44100);
            bench.Tone(0, 1000);
            bench.Tone(1, 1001);
            bench.Tone(2, 333);
            bench.Write(6, 9);
            for (int channel = 0; channel < 3; channel++)
            {
                bench.Level(channel, 15);
            }

            for (int mixer = 0; mixer < 64; mixer++)
            {
                bench.Write(7, mixer);
                bench.RunClocks(Clock / 20);
            }

            for (int i = 0; i < bench.Pushed.Count; i++)
            {
                Assert.That(Math.Abs(bench.Pushed[i]), Is.LessThan(1f), "sample " + i);
            }
        }
    }
}
