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
    /// The noise register of the YM2149 and the sound output of the Atari ST behind the chip.
    /// </summary>
    /// <remarks>
    /// Sources: Yamaha YM2149 data sheet; Atari circuit diagram C100166: the three outputs joined, 1 kilohm (R24) and
    /// 0.1 microfarad (C38) to ground, 100 microfarad (C37) to a transistor with 5.1 and 10 kilohm at its base. The
    /// numbers expected here are worked out from these parts, with the outputs as resistors to 5 V that give
    /// 1.15 V at 1 kilohm (data sheet: 0.96 to 1.35 V).
    /// </remarks>
    [TestFixture]
    public class YM2149StOutputTests
    {
        private const double Load = 1000.0;
        private const double Base = 1 / (1 / 5100.0 + 1 / 10000.0 + 1 / 47000.0);
        private const double OneChannel = 1.15 / 5;

        /// <summary>
        /// Joined outputs share one load: with v = 1.15 / 5 for one, n of them give n g / (1 + n g), g = v / (1 - v).
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void JoinedChannels_ShareTheLoad(int channels)
        {
            YM2149Bench bench = new YM2149Bench();
            for (int i = 0; i < channels; i++) bench.Level(i, 15);
            double sum = channels * OneChannel / (1 - OneChannel);
            Assert.That(bench.Peak(8), Is.EqualTo(sum / (1 + sum)).Within(1e-5));
        }

        /// <summary>
        /// The noise register: 17 bits, the new top bit is bit 0 exclusive-or bit 3, so each output bit is that of 17
        /// shifts before exclusive-or that of 14 before. It returns after 131071 shifts, 65536 of them ones. With
        /// period 1 there is a shift every 16 clocks (data sheet: clock / (16 x NP)).
        /// </summary>
        [Test]
        public void Noise_RunsThroughAllStates()
        {
            const int Length = 131071;
            YM2149Bench bench = new YM2149Bench();
            bench.Level(0, 15);
            bench.Write(7, 0x37);
            bench.Write(6, 1);
            float[] samples = bench.Listen(2 * (Length + 100));
            int ones = 0;
            for (int i = 0; i < Length + 100; i++)
            {
                bool bit = samples[2 * i + 1] > 0;
                if (i < Length && bit) ones++;
                if (i >= 17) Assert.That(bit, Is.EqualTo((samples[2 * i - 33] > 0) ^ (samples[2 * i - 27] > 0)), "shift " + i);
                if (i >= Length) Assert.That(bit, Is.EqualTo(samples[2 * (i - Length) + 1] > 0), "round again " + i);
            }
            Assert.That(ones, Is.EqualTo(65536));
        }

        /// <summary>
        /// The low-pass gets faster with the level: from silence to a steady level, 63 per cent takes the 0.1
        /// microfarad times the load, base and chip resistance side by side.
        /// </summary>
        [TestCase(1)]
        [TestCase(3)]
        public void RisingEdge_IsFasterWhenLouder(int channels)
        {
            const int Rate = 1_000_000;
            YM2149Bench bench = new YM2149Bench(Rate);
            bench.RunClocks(200);
            bench.Pushed.Clear();
            for (int i = 0; i < channels; i++) bench.Level(i, 15);
            bench.RunClocks(2000);

            double chip = channels * OneChannel / (1 - OneChannel) / Load;
            double all = chip + 1 / Load + 1 / Base;
            double top = chip / all;
            int start = 0;
            while (bench.Pushed[start] == 0) start++;
            int reached = start;
            while (bench.Pushed[reached] < top * (1 - Math.Exp(-1))) reached++;
            Assert.That((reached - start) / (double)Rate, Is.EqualTo(0.1e-6 / all).Within(3e-6), "seconds to 63 per cent");
            Assert.That(bench.Pushed[^1], Is.EqualTo(top).Within(0.5).Percent, "the level behind the filter");
        }

        /// <summary>
        /// The coupling capacitor takes the steady part away slowly: 100 microfarad times the base circuit plus what
        /// lies in front of it, 0.4 s, which is 0.4 Hz.
        /// </summary>
        [TestCase(8000)]
        [TestCase(48000)]
        public void SteadyLevel_IsGoneSlowly(int rate)
        {
            YM2149Bench bench = new YM2149Bench(rate);
            bench.Level(0, 15);
            double chip = OneChannel / (1 - OneChannel) / Load;
            double seconds = 100e-6 * (Base + 1 / (1 / Load + chip));
            bench.RunClocks((int)(YM2149Bench.Clock * (seconds + 0.01)));
            int early = rate / 100;
            float first = bench.Pushed[early];
            Assert.That(first, Is.GreaterThan(0.1f));
            Assert.That(bench.Pushed[early + (int)(seconds * rate) - 1] / first, Is.EqualTo(Math.Exp(-1)).Within(0.005));
        }

        /// <summary>The volume of the chip in the mixer window is the mixer's work and is not applied twice.</summary>
        [Test]
        public void Volume_IsLeftToTheMixer()
        {
            YM2149Bench loud = new YM2149Bench(48000);
            YM2149Bench soft = new YM2149Bench(48000);
            soft.Chip.SoundState.Volume = 0.5f;
            loud.Level(0, 15);
            soft.Level(0, 15);
            loud.RunClocks(10_000);
            soft.RunClocks(10_000);
            Assert.That(soft.Pushed, Is.EqualTo(loud.Pushed));
        }
    }
}
