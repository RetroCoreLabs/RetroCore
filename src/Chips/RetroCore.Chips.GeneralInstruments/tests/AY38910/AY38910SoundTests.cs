//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.GeneralInstruments.Tests
{
    /// <summary>
    /// The sound of the AY-3-8910 against General Instrument's data manual of February 1979 (page numbers are its own).
    /// </summary>
    [TestFixture]
    public sealed class AY38910SoundTests
    {
        // Volts of the 16 levels: Matthew Westcott, "AY output measurements", comp.sys.sinclair, 21 December 2001.
        private static readonly double[] s_volts =
        [
            1.147, 1.162, 1.169, 1.178, 1.192, 1.213, 1.238, 1.299,
            1.336, 1.457, 1.573, 1.707, 1.882, 2.06, 2.32, 2.58,
        ];

        /// <summary>
        /// The frequency is clock / 16 TP (page 19), so each half of the wave lasts TP steps of 8 clocks. Every period
        /// a program can set is tried, on one channel each.
        /// </summary>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void Tone_EachOfThe4095PeriodsHasItsLength(int channel)
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, AY38910Bench.AllOff & ~(1 << channel));
            bench.Write(8 + channel, 15);
            List<int> wrong = new List<int>();

            for (int period = 1; period <= 4095; period++)
            {
                bench.Chip.Reset();
                bench.Write(7, AY38910Bench.AllOff & ~(1 << channel));
                bench.Write(8 + channel, 15);
                bench.Tone(channel, period);
                float[] wave = bench.ListenFast((2 * period) + 1);
                bool good = wave[0] == 0f && wave[period - 1] == 0f && wave[period] == 1f
                    && wave[(2 * period) - 1] == 1f && wave[2 * period] == 0f;
                if (!good) wrong.Add(period);
            }

            Assert.That(wrong, Is.Empty);
        }

        /// <summary>
        /// The manual's two examples with a clock of 2 MHz (page 19): period 125 is 1 kHz and 1250 is 100 Hz.
        /// </summary>
        [TestCase(125, 1000)]
        [TestCase(1250, 100)]
        public void Tone_ManualExamples(int period, int hertz)
        {
            AY38910Bench bench = new AY38910Bench(44_100);
            bench.Write(7, 0x3E);
            bench.Write(8, 15);
            bench.Tone(0, period);

            Assert.That(CountRises(bench.Listen(44_100)), Is.EqualTo(hertz).Within(1));
        }

        /// <summary>
        /// The manual gives 1 as the lowest period (page 18) and says nothing of 0. Here it counts as 1.
        /// </summary>
        [Test]
        public void Tone_PeriodZeroCountsAsOne()
        {
            Assert.That(TonesOf(0), Is.EqualTo(TonesOf(1)));

            static float[] TonesOf(int period)
            {
                AY38910Bench bench = new AY38910Bench();
                bench.Write(7, 0x3E);
                bench.Write(8, 15);
                bench.Tone(0, period);
                return bench.Listen(64);
            }
        }

        /// <summary>
        /// A new period does not start the wave again. One shorter than what has been counted turns it over at once.
        /// </summary>
        [Test]
        public void Tone_NewPeriodGoesOnFromTheCount()
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, 0x3E);
            bench.Write(8, 15);
            bench.Tone(0, 100);
            bench.Listen(60);
            bench.Tone(0, 70);
            float[] longer = bench.Listen(11);
            Assert.That(longer[9], Is.EqualTo(0f), "step 70 of the low half");
            Assert.That(longer[10], Is.EqualTo(1f), "the high half");

            bench.Listen(40);
            bench.Tone(0, 20);
            float[] shorter = bench.Listen(2);
            Assert.That(shorter[1], Is.EqualTo(0f), "already past the new period");
        }

        /// <summary>
        /// The noise changes at clock / 16 NP (page 20), so a value lasts 2 NP steps, or a whole number of times that.
        /// </summary>
        [TestCase(0, 2)]
        [TestCase(1, 2)]
        [TestCase(2, 4)]
        [TestCase(7, 14)]
        [TestCase(31, 62)]
        public void Noise_ChangesOnlyAtItsPeriod(int period, int steps)
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, 0x37);
            bench.Write(8, 15);
            bench.Write(6, period);
            float[] noise = bench.Listen(steps * 400);

            int shortest = int.MaxValue;
            int start = 0;
            for (int i = 1; i < noise.Length; i++)
            {
                if (noise[i] == noise[i - 1]) continue;
                Assert.That(i % steps, Is.Zero, $"a change at step {i}");
                shortest = Math.Min(shortest, i - start);
                start = i;
            }

            Assert.That(shortest, Is.EqualTo(steps));
        }

        /// <summary>
        /// The sequence that Maarten ter Huurne worked out from recordings: 17 bits, a new bit that is 1 when bits 0 and 3
        /// are equal, 2^17 - 1 values before it repeats.
        /// </summary>
        [Test]
        public void Noise_Is17BitSequenceOfFullLength()
        {
            const int Length = (1 << 17) - 1;
            AY38910Bench bench = new AY38910Bench();
            bench.Write(7, 0x37);
            bench.Write(8, 15);
            bench.Write(6, 1);
            float[] samples = bench.Listen(2 * (Length + 2000));

            int ones = 0;
            int wrong = 0;
            for (int i = 0; i < Length; i++)
            {
                int now = Bit(i);
                ones += now;
                if (Bit(i + 17) != (now == Bit(i + 3) ? 1 : 0) && i + 17 < Length + 2000) wrong++;
            }

            for (int i = 0; i < 2000; i++)
            {
                if (Bit(i) != Bit(i + Length)) wrong++;
            }

            Assert.That(wrong, Is.Zero);
            Assert.That(ones, Is.EqualTo(Length / 2), "half of them are 1");

            int Bit(int index) => samples[2 * index] != 0f ? 1 : 0;
        }

        /// <summary>
        /// Register 7 (page 21): a 0 lets tone or noise through, and a channel plays where both are high. With both off
        /// it stays at its level: "Disabling noise and tone does not turn off a channel."
        /// </summary>
        [Test]
        public void Mixer_AllCombinationsOnAllChannels([Range(0, 2)] int channel, [Range(0, 3)] int setting)
        {
            const int Steps = 4000;
            float[] tone = Play(channel, 2);
            float[] noise = Play(channel, 1);
            float[] both = Play(channel, setting);

            for (int i = 0; i < Steps; i++)
            {
                bool expected = ((setting & 1) != 0 || tone[i] != 0f) && ((setting & 2) != 0 || noise[i] != 0f);
                Assert.That(both[i], Is.EqualTo(expected ? 1f : 0f), $"step {i}");
            }

            static float[] Play(int channel, int off)
            {
                AY38910Bench bench = new AY38910Bench();
                bench.Tone(channel, 23);
                bench.Write(6, 5);
                int bits = ((off & 1) << channel) | ((off >> 1) << (channel + 3));
                int mine = 9 << channel;
                bench.Write(7, (AY38910Bench.AllOff & ~mine) | bits);
                bench.Write(8 + channel, 15);
                return bench.Listen(Steps)[..Steps];
            }
        }

        /// <summary>
        /// The 16 amplitudes on each channel, as measured on a chip; 0 is silence: "the all zeroes code is used to turn a
        /// channel off" (page 23).
        /// </summary>
        [Test]
        public void Amplitude_The16LevelsAreTheMeasuredOnes([Range(0, 2)] int channel)
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Chip.OutputWiring = AY38910OutputWiring.OwnResistors;
            for (int level = 0; level < 16; level++)
            {
                bench.Write(8 + channel, level);
                double expected = (s_volts[level] - s_volts[0]) / (s_volts[15] - s_volts[0]);
                Assert.That(bench.Listen(1)[0], Is.EqualTo(expected).Within(1e-6), $"level {level}");
            }

            bench.Write(8 + channel, 0);
            Assert.That(bench.Listen(1)[0], Is.EqualTo(0f));
        }

        /// <summary>
        /// With the three outputs tied together each level is still louder than the one below, and the highest is the same.
        /// </summary>
        [Test]
        public void Amplitude_TiedTogetherRisesFromSilenceToOne([Range(0, 2)] int channel)
        {
            AY38910Bench bench = new AY38910Bench();
            float before = -1f;
            for (int level = 0; level < 16; level++)
            {
                bench.Write(8 + channel, level);
                float now = bench.Listen(1)[0];
                Assert.That(now, Is.GreaterThan(before), $"level {level}");
                if (level == 0) Assert.That(now, Is.EqualTo(0f));
                before = now;
            }

            Assert.That(before, Is.EqualTo(1f));
        }

        /// <summary>
        /// Three loud channels on one wire: GI's photo of three mixed tones shows the levels 1, 1.58 and 1.98 above the
        /// lowest (page 31, Fig. 13). The sum from the measured volts has to be within 5 % of it.
        /// </summary>
        [Test]
        public void Mix_TiedTogetherIsAsInThePhoto()
        {
            float[] levels = LoudChannels(AY38910OutputWiring.TiedTogether);
            Assert.That(levels[1] / levels[0], Is.EqualTo(1.58).Within(5).Percent);
            Assert.That(levels[2] / levels[0], Is.EqualTo(1.98).Within(5).Percent);
        }

        /// <summary>
        /// With a resistor for each output into a steady point, as on the Spectrum 128, the channels add up.
        /// </summary>
        [Test]
        public void Mix_OwnResistorsAddUp()
        {
            float[] levels = LoudChannels(AY38910OutputWiring.OwnResistors);
            Assert.That(levels[1], Is.EqualTo(2f).Within(1e-5));
            Assert.That(levels[2], Is.EqualTo(3f).Within(1e-5));
        }

        /// <summary>
        /// The pictures of the 16 shapes (pages 26 and 27, Figs. 7 and 8): D is one cycle down, U one up, 0 and F hold.
        /// </summary>
        [TestCase(0x0, "D000")]
        [TestCase(0x1, "D000")]
        [TestCase(0x2, "D000")]
        [TestCase(0x3, "D000")]
        [TestCase(0x4, "U000")]
        [TestCase(0x5, "U000")]
        [TestCase(0x6, "U000")]
        [TestCase(0x7, "U000")]
        [TestCase(0x8, "DDDD")]
        [TestCase(0x9, "D000")]
        [TestCase(0xA, "DUDU")]
        [TestCase(0xB, "DFFF")]
        [TestCase(0xC, "UUUU")]
        [TestCase(0xD, "UFFF")]
        [TestCase(0xE, "UDUD")]
        [TestCase(0xF, "U000")]
        public void Envelope_ShapeIsAsInThePicture(int shape, string cycles)
        {
            const int Period = 3;
            float[] levels = FixedLevels();
            AY38910Bench bench = new AY38910Bench();
            bench.Write(8, 0x10);
            bench.Write(11, Period);
            bench.Write(13, shape);
            float[] played = bench.Listen(cycles.Length * 16 * 2 * Period);

            for (int i = 0; i < cycles.Length * 16; i++)
            {
                int place = i % 16;
                int level = cycles[i / 16] switch
                {
                    'D' => 15 - place,
                    'U' => place,
                    'F' => 15,
                    _ => 0,
                };
                for (int step = 0; step < 2 * Period; step++)
                {
                    Assert.That(played[(i * 2 * Period) + step], Is.EqualTo(levels[level]), $"place {i}, step {step}");
                }
            }
        }

        /// <summary>
        /// One cycle lasts 256 EP clocks (page 24), which is 32 EP steps. Each bit of the 16-bit period is tried.
        /// </summary>
        [Test]
        public void Envelope_CycleLasts256TimesThePeriod([Range(0, 15)] int bit)
        {
            int period = 1 << bit;
            AY38910Bench bench = new AY38910Bench();
            bench.Write(8, 0x10);
            bench.Write(11, period & 0xFF);
            bench.Write(12, period >> 8);
            bench.Write(13, 0x0D);

            // The rise ends at its highest level after 15 of the 16 levels.
            float[] rise = bench.Listen((30 * period) + 1);
            Assert.That(rise[(30 * period) - 1], Is.LessThan(1f));
            Assert.That(rise[30 * period], Is.EqualTo(1f));
        }

        /// <summary>
        /// The manual says nothing of an envelope period of 0. Here it counts as 1.
        /// </summary>
        [Test]
        public void Envelope_PeriodZeroCountsAsOne()
        {
            Assert.That(Play(0), Is.EqualTo(Play(1)));

            static float[] Play(int period)
            {
                AY38910Bench bench = new AY38910Bench();
                bench.Write(8, 0x10);
                bench.Write(11, period);
                bench.Write(13, 0x0E);
                return bench.Listen(200);
            }
        }

        /// <summary>
        /// Each write of register 13 starts the shape again, also the same one; GI's gunshot needs it (page 54).
        /// </summary>
        [Test]
        public void Envelope_WritingTheShapeStartsItAgain()
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Write(8, 0x10);
            bench.Write(11, 1);
            bench.Write(13, 0);
            bench.Listen(100);
            Assert.That(bench.Listen(1)[0], Is.EqualTo(0f), "the shape is over");

            bench.Write(13, 0);
            Assert.That(bench.Listen(1)[0], Is.EqualTo(1f));
        }

        /// <summary>
        /// All three channels can take the envelope, and a fixed one beside them keeps its level.
        /// </summary>
        [Test]
        public void Envelope_OnlyOnTheChannelsWithBitM()
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Chip.OutputWiring = AY38910OutputWiring.OwnResistors;
            bench.Write(8, 0x1F);
            bench.Write(9, 0x0F);
            bench.Write(10, 0x10);
            bench.Write(11, 1);
            bench.Write(13, 0x09);

            Assert.That(bench.Listen(1)[0], Is.EqualTo(3f).Within(1e-5), "all at the highest level");
            bench.Listen(40);
            Assert.That(bench.Listen(1)[0], Is.EqualTo(1f).Within(1e-5), "B alone");
        }

        /// <summary>
        /// Silence is exactly 0, and behind the capacitor a tone has no constant part.
        /// </summary>
        [Test]
        public void Output_HasNoConstantOffset()
        {
            AY38910Bench bench = new AY38910Bench(44_100);
            float[] silence = bench.Listen(1000);
            for (int i = 0; i < silence.Length; i++) Assert.That(silence[i], Is.EqualTo(0f));

            bench.Write(7, 0x3E);
            bench.Write(8, 15);
            bench.Tone(0, 125);
            float[] tone = bench.Listen(3 * 44_100);
            double sum = 0;
            float highest = 0f;
            float lowest = 0f;
            for (int i = 0; i < tone.Length; i++)
            {
                float left = tone[i];
                float right = tone[i];
                bench.Chip.SoundState.OutputFilter!.Process(ref left, ref right);
                Assert.That(right, Is.EqualTo(left));
                if (i < 2 * 44_100) continue;
                sum += left;
                highest = Math.Max(highest, left);
                lowest = Math.Min(lowest, left);
            }

            Assert.That(sum / 44_100, Is.EqualTo(0.0).Within(0.001));
            Assert.That(highest, Is.EqualTo(0.5f).Within(0.02));
            Assert.That(lowest, Is.EqualTo(-0.5f).Within(0.02));
        }

        /// <summary>
        /// The loudness given to the constructor is the sample of one loud channel.
        /// </summary>
        [TestCase(0.25f)]
        [TestCase(0.5f)]
        public void Output_VolumeIsTheSampleOfOneLoudChannel(float volume)
        {
            AY38910 chip = new AY38910(0, "PSG", 4_000_000, 44_100, volume);
            AY38910Bench listener = new AY38910Bench();
            chip.RegisterWithSoundMixer(listener);
            chip.Write(0, 7);
            chip.Write(1, 0x3F);
            chip.Write(0, 8);
            chip.Write(1, 15);
            for (int i = 0; i < 100; i++) chip.Tick();

            Assert.That(listener.Pushed[^1], Is.EqualTo(volume).Within(1e-6));
        }

        /// <summary>
        /// A change between two samples counts for the part of the sample it lasted.
        /// </summary>
        [Test]
        public void Sample_IsTheMeanOverItsTime()
        {
            AY38910Bench bench = new AY38910Bench(20_000);    // 100 clocks for a sample
            bench.Listen(1);
            for (int i = 0; i < 30; i++) bench.Chip.Tick();
            bench.Write(8, 15);

            Assert.That(bench.Listen(1)[0], Is.EqualTo(0.7f).Within(1e-6));
        }

        /// <summary>
        /// One second of clocks gives one second of samples, for rates that do not go into the clock too.
        /// </summary>
        [TestCase(22_050)]
        [TestCase(44_100)]
        [TestCase(48_000)]
        [TestCase(96_000)]
        public void SampleRate_IsExact(int rate)
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Chip.SetSampleRate(rate);
            for (int i = 0; i < AY38910Bench.Clock; i++) bench.Chip.Tick();

            Assert.That(bench.Pushed, Has.Count.EqualTo(rate));
        }

        /// <summary>
        /// Render runs the chip and gives left and right with the pan of the chip.
        /// </summary>
        [Test]
        public void Render_GivesTheSameWaveAsTheMixerGets()
        {
            AY38910Bench pushed = new AY38910Bench(44_100);
            AY38910Bench rendered = new AY38910Bench(44_100);
            SetUp(pushed);
            SetUp(rendered);
            rendered.Chip.SoundState.Pan = -1f;
            float[] expected = pushed.Listen(500);
            float[] buffer = new float[1002];

            Assert.That(rendered.Chip.Render(buffer, 2, 500), Is.EqualTo(500));
            for (int i = 0; i < 500; i++)
            {
                Assert.That(buffer[2 + (2 * i)], Is.EqualTo(expected[i]), $"left {i}");
                Assert.That(buffer[3 + (2 * i)], Is.EqualTo(0f), $"right {i}");
            }

            static void SetUp(AY38910Bench bench)
            {
                bench.Write(7, 0x36);
                bench.Write(8, 15);
                bench.Tone(0, 77);
                bench.Write(6, 3);
            }
        }

        /// <summary>
        /// The reset stops the sound and starts everything again from the beginning.
        /// </summary>
        [Test]
        public void Reset_PlaysTheSameAgain()
        {
            AY38910Bench bench = new AY38910Bench(44_100);
            float[] first = Play(bench);
            bench.Chip.Reset();
            Assert.That(bench.Listen(1)[0], Is.EqualTo(0f));
            bench.Chip.Reset();

            Assert.That(Play(bench), Is.EqualTo(first));

            static float[] Play(AY38910Bench bench)
            {
                bench.Write(7, 0x08);
                bench.Tone(0, 31);
                bench.Tone(1, 900);
                bench.Write(6, 9);
                bench.Write(8, 15);
                bench.Write(9, 0x10);
                bench.Write(10, 12);
                bench.Write(11, 40);
                bench.Write(13, 0x0E);
                return bench.Listen(3000);
            }
        }

        private static float[] FixedLevels()
        {
            AY38910Bench bench = new AY38910Bench();
            float[] levels = new float[16];
            for (int level = 0; level < 16; level++)
            {
                bench.Write(8, level);
                levels[level] = bench.Listen(1)[0];
            }

            return levels;
        }

        private static float[] LoudChannels(AY38910OutputWiring wiring)
        {
            AY38910Bench bench = new AY38910Bench();
            bench.Chip.OutputWiring = wiring;
            float[] levels = new float[3];
            for (int channel = 0; channel < 3; channel++)
            {
                bench.Write(8 + channel, 15);
                levels[channel] = bench.Listen(1)[0];
            }

            return levels;
        }

        private static int CountRises(float[] samples)
        {
            int rises = 0;
            for (int i = 1; i < samples.Length; i++)
            {
                if (samples[i - 1] <= 0.5f && samples[i] > 0.5f) rises++;
            }

            return rises;
        }
    }
}
