//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Yamaha.Tests
{
    /// <summary>
    /// The YM3812's envelope, phase and noise generators, its tremolo and vibrato, and how the
    /// slots feed each other, sample by sample.
    /// </summary>
    /// <remarks>
    /// The figures are from Yamaha's YM3812 Application Manual (catalog LSI-2438124, 1994) and
    /// from published measurements of real chips of the family: the "Yamaha OPL-3 research" forum
    /// (forums.submarine.org.uk, posts by carbon14 and opl3, a YMF262) and the "YM2413 Reverse
    /// Engineering Notes" by Wouter Vermaelen (a YM2413).
    /// </remarks>
    [TestFixture]
    public class YM3812GeneratorTests
    {
        private const int Modulator = 0;
        private const int Carrier = 3;

        // More samples than the longest time in Table 3-6 (39280.64 ms).
        private const int LongestWait = 2000000;

        // States of SlotEnvelopeState.
        private const int Attack = 0;
        private const int Decay = 1;
        private const int Sustain = 2;
        private const int Release = 3;

        // Table 3-6 (p.16), 0 dB - 96 dB columns, in hundredths of a millisecond, rates 1.0 to
        // 15.3.
        private static readonly int[] s_attackTimes =
        {
            282624, 225280, 188416, 159744, 141312, 112640, 94208, 79872, 70656, 56320, 47104, 39936,
            35328, 28160, 23552, 19968, 17664, 14080, 11776, 9984, 8832, 7040, 5888, 4992,
            4416, 3520, 2944, 2496, 2208, 1760, 1472, 1248, 1104, 880, 736, 624,
            552, 440, 368, 312, 276, 220, 184, 156, 140, 112, 92, 80,
            70, 56, 46, 42, 38, 30, 24, 20, 0, 0, 0, 0,
        };

        private static readonly int[] s_decayTimes =
        {
            3928064, 3141632, 2617344, 2244608, 1964032, 1570816, 1308672, 1122304, 982016, 785408, 654336, 561152,
            491008, 392704, 327168, 280576, 245504, 196352, 163584, 140288, 122752, 98176, 81792, 70144,
            61376, 49088, 40896, 35072, 30688, 24544, 20448, 17536, 15344, 12272, 10224, 8768,
            7672, 6136, 5112, 4384, 3836, 3068, 2556, 2192, 1920, 1536, 1280, 1096,
            960, 768, 640, 548, 480, 384, 320, 274, 240, 240, 240, 240,
        };

        // ── Envelope times ───────────────────────────────────────────────

        [Test]
        public void Every_attack_time_of_table_3_6_comes_out_to_the_sample()
        {
            // One sample is 0.02 ms at 3.6 MHz. The shared counter is at 1 on the first sample.
            for (int rate = 4; rate < 60; rate++)
            {
                YM3812 chip = SlotWithRate(rate, attack: true);
                chip.Tick();
                KeyOn(chip, rate);
                int samples = 0;
                do
                {
                    chip.Tick();
                    samples++;
                }
                while (chip.SlotEnvelope(Carrier) != 0 && samples < LongestWait);

                Assert.That(samples * 2, Is.EqualTo(s_attackTimes[rate - 4]), $"rate {rate >> 2}.{rate & 3}");
            }
        }

        [Test]
        public void Every_decay_time_of_table_3_6_comes_out_to_the_sample()
        {
            // The times are for a fall of 480 steps of 0.1875 dB. The note is keyed so that the
            // first sample that can fall meets the counter at 1 (modulo 16384, the longest
            // pattern): the two samples before it stand at the peak. Rates 1.0 to 3.3 repeat
            // the rows above with doubled times and take long, so they are left out.
            for (int rate = 16; rate < 64; rate++)
            {
                YM3812 chip = SlotWithRate(rate, attack: false);
                Tick(chip, 16383);
                KeyOn(chip, rate);
                Tick(chip, 2);
                Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(0));
                int samples = 0;
                do
                {
                    chip.Tick();
                    samples++;
                }
                while (chip.SlotEnvelope(Carrier) < 480 && samples < LongestWait);

                Assert.That(samples * 2, Is.EqualTo(s_decayTimes[rate - 4]), $"rate {rate >> 2}.{rate & 3}");
            }
        }

        // ── Envelope steps and states ────────────────────────────────────

        [Test]
        public void Attack_at_rate_14_goes_through_the_measured_levels()
        {
            // carbon14, "Envelopes", 2012-06-08: from the bottom, and again from 60.
            int[] levels = { 383, 287, 215, 161, 120, 89, 66, 49, 36, 26, 19, 14, 10, 7, 5, 3, 2, 1, 0 };
            YM3812 chip = SlotWithRate(56, attack: true);
            KeyOn(chip, 56);
            for (int i = 0; i < levels.Length; i++)
            {
                chip.Tick();
                Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(levels[i]), $"sample {i}");
            }

            int[] again = { 44, 32, 23, 17, 12, 8, 5, 3, 2, 1, 0 };
            Write(chip, 0x60 + Carrier, 0xED);
            TickUntilLevel(chip, 60);
            Write(chip, 0x80 + Carrier, 0xF0);
            Write(chip, 0xB0, 0x00);
            chip.Tick();
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(60), "release rate 0 holds the level");
            KeyOn(chip, 56);
            for (int i = 0; i < again.Length; i++)
            {
                chip.Tick();
                Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(again[i]), $"second note, sample {i}");
            }
        }

        [Test]
        public void Attack_below_rate_14_takes_an_eighth_and_one()
        {
            // opl3, "Envelopes", 2012-01-16: 511, 447, 391, 342, 299, 261, 228, 199, 174, 152.
            int[] levels = { 447, 391, 342, 299, 261, 228, 199, 174, 152 };
            YM3812 chip = SlotWithRate(52, attack: true);
            KeyOn(chip, 52);
            for (int i = 0; i < levels.Length; i++)
            {
                chip.Tick();
                Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(levels[i]), $"sample {i}");
            }
        }

        // The samples between steps (carbon14, "Envelopes", 2012-05-21).
        [TestCase(40, new[] { 8, 8, 8, 8 })]
        [TestCase(41, new[] { 8, 8, 8, 4, 4 })]
        [TestCase(42, new[] { 8, 4, 4, 8, 4, 4 })]
        [TestCase(43, new[] { 8, 4, 4, 4, 4, 4, 4 })]
        [TestCase(44, new[] { 4, 4, 4, 4 })]
        [TestCase(45, new[] { 4, 4, 4, 2, 2 })]
        public void Decay_steps_have_the_measured_lengths(int rate, int[] lengths)
        {
            YM3812 chip = SlotWithRate(rate, attack: false);
            KeyOn(chip, rate);
            // Gaps of two whole patterns after a few steps.
            var gaps = new int[lengths.Length * 2];
            TickUntilLevel(chip, 0);
            TickUntilLevel(chip, 3);
            int level = 3;
            int gap = 0;
            int found = 0;
            for (int i = 0; i < LongestWait && found < gaps.Length; i++)
            {
                chip.Tick();
                gap++;
                if (chip.SlotEnvelope(Carrier) != level)
                {
                    Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(level + 1));
                    level++;
                    gaps[found++] = gap;
                    gap = 0;
                }
            }
            bool matched = false;
            for (int start = 0; start < lengths.Length; start++)
            {
                bool same = true;
                for (int i = 0; i < lengths.Length; i++)
                {
                    same &= gaps[start + i] == lengths[i];
                }
                matched |= same;
            }
            Assert.That(matched, Is.True, $"gaps {string.Join(",", gaps)}");
        }

        [Test]
        public void Slots_with_the_same_rate_step_together_whenever_they_were_keyed()
        {
            // One counter for all: a second note keyed 5 samples later steps with the first.
            var chip = new YM3812();
            chip.Reset();
            for (int channel = 0; channel < 2; channel++)
            {
                Write(chip, 0x60 + Carrier + channel, 0xF9);
                Write(chip, 0x80 + Carrier + channel, 0xF0);
            }
            Write(chip, 0xB0, 0x20);
            Tick(chip, 5);
            Write(chip, 0xB1, 0x20);
            Tick(chip, 3);
            int first = chip.SlotEnvelope(Carrier);
            int second = chip.SlotEnvelope(Carrier + 1);
            int steps = 0;
            for (int i = 0; i < 400; i++)
            {
                chip.Tick();
                bool firstStepped = chip.SlotEnvelope(Carrier) != first;
                bool secondStepped = chip.SlotEnvelope(Carrier + 1) != second;
                Assert.That(secondStepped, Is.EqualTo(firstStepped), $"sample {i}");
                first = chip.SlotEnvelope(Carrier);
                second = chip.SlotEnvelope(Carrier + 1);
                steps += firstStepped ? 1 : 0;
            }
            Assert.That(steps, Is.GreaterThan(10));
        }

        [Test]
        public void Peak_and_sustain_level_stand_for_at_least_two_samples()
        {
            // carbon14, "Envelopes", 2012-07-03; here with the fastest rates.
            YM3812 chip = new YM3812();
            chip.Reset();
            Write(chip, 0x60 + Carrier, 0xFF);
            Write(chip, 0x80 + Carrier, 0x1F);
            Write(chip, 0xB0, 0x20);

            int[] expected = { 0, 0, 4, 8, 12, 16, 16, 20, 24 };
            for (int i = 0; i < expected.Length; i++)
            {
                chip.Tick();
                Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(expected[i]), $"sample {i}");
            }
        }

        [Test]
        public void Level_above_the_envelope_is_not_met_any_more()
        {
            // Vermaelen, 2015-12-31, experiment b2: the sustain level is moved to a louder level
            // than the falling envelope has reached, and the decay goes on to the bottom.
            YM3812 chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, 0x20);
            Write(chip, 0x60 + Carrier, 0xFC);
            Write(chip, 0x80 + Carrier, 0x80);
            Write(chip, 0xB0, 0x20);
            chip.Tick();
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(0));
            TickUntilLevel(chip, 100);
            Write(chip, 0x80 + Carrier, 0x20);
            Tick(chip, 2000);

            Assert.That(chip.SlotEnvelope(Carrier), Is.GreaterThanOrEqualTo(496));
        }

        [Test]
        public void Clearing_eg_typ_in_a_held_note_lets_it_fall()
        {
            // carbon14, "Envelopes", 2012-07-11.
            YM3812 chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, 0x20);
            Write(chip, 0x60 + Carrier, 0xFC);
            Write(chip, 0x80 + Carrier, 0x0C);
            Write(chip, 0xB0, 0x20);
            Tick(chip, 200);
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(0));
            Assert.That(chip.SlotEnvelopeState(Carrier), Is.EqualTo(Sustain));

            Write(chip, 0x20 + Carrier, 0x00);
            Tick(chip, 200);
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(100).Within(1), "rate 12.0: a step every two samples");
        }

        [Test]
        public void Attack_under_way_stands_still_at_rate_15_but_key_on_takes_no_time()
        {
            // Vermaelen, 2017-01-26, section 2.8.
            YM3812 chip = SlotWithRate(40, attack: true);
            KeyOn(chip, 40);
            Tick(chip, 40);
            int level = chip.SlotEnvelope(Carrier);
            Assert.That(level, Is.InRange(1, 510));
            Write(chip, 0x60 + Carrier, 0xF0);
            Tick(chip, 100);
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(level));
            Assert.That(chip.SlotEnvelopeState(Carrier), Is.EqualTo(Attack));

            Write(chip, 0xB0, 0x00);
            chip.Tick();
            Write(chip, 0xB0, 0x20);
            chip.Tick();
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(0));
        }

        [Test]
        public void Key_off_releases_from_the_attack_and_the_envelope_ends_at_the_last_step()
        {
            YM3812 chip = SlotWithRate(40, attack: true);
            Write(chip, 0x80 + Carrier, 0xFF);
            KeyOn(chip, 40);
            Tick(chip, 100);
            Write(chip, 0xB0, 0x00);
            chip.Tick();
            Assert.That(chip.SlotEnvelopeState(Carrier), Is.EqualTo(Release));
            Tick(chip, 200);
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(511));
        }

        [Test]
        public void Key_scaling_of_rate_follows_table_3_2_and_note_select()
        {
            // p.11-12: with block 2 and F-number bits 01 the number N is 5 (NOTE SEL 0) or 4
            // (NOTE SEL 1); KSR 1 adds N, KSR 0 adds N / 4 = 1. Attack rate 11: 11.0 + 5 = 12.1.
            Assert.That(AttackSamples(11, 0x09, ksr: true, noteSelect: false), Is.EqualTo(s_attackTimes[49 - 4] / 2));
            Assert.That(AttackSamples(11, 0x09, ksr: true, noteSelect: true), Is.EqualTo(s_attackTimes[48 - 4] / 2));
            Assert.That(AttackSamples(11, 0x09, ksr: false, noteSelect: false), Is.EqualTo(s_attackTimes[45 - 4] / 2));
        }

        // ── Phase, modulation ────────────────────────────────────────────

        [Test]
        public void Key_on_starts_the_wave_from_phase_0()
        {
            YM3812 chip = Tone(0x0);
            Tick(chip, 1000);
            Assert.That(chip.SlotPhaseOut(Carrier), Is.Not.EqualTo(0));
            Write(chip, 0xB0, 0x12);
            chip.Tick();
            Write(chip, 0xB0, 0x32);
            chip.Tick();
            Assert.That(chip.SlotPhaseOut(Carrier), Is.EqualTo(0));
            chip.Tick();
            Assert.That(chip.SlotPhaseOut(Carrier), Is.EqualTo((577 * 8) >> 9));
        }

        // FB 1 to 7 is pi/16 to 4 pi for two full outputs (p.19, Table 3-8); 1024 is 2 pi.
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        public void Feedback_is_the_sum_of_the_last_two_outputs(int feedback)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Modulator, 0x21);
            Write(chip, 0x60 + Modulator, 0xF0);
            Write(chip, 0xA0, 0x41);
            Write(chip, 0xC0, (byte)((feedback << 1) | 1));
            Write(chip, 0xB0, 0x32);
            int last = 0;
            int before = 0;
            bool moved = false;
            for (int i = 0; i < 500; i++)
            {
                chip.Tick();
                int shift = feedback == 0 ? 0 : (last + before) >> (9 - feedback);
                int expected = YM3812.OperatorOutput(chip.SlotPhaseOut(Modulator) + shift, 0, 0);
                if (i != 0)
                {
                    // The note's first sample still has the level from before the key on.
                    Assert.That(chip.SlotOutput(Modulator), Is.EqualTo(expected), $"sample {i}");
                }
                moved |= shift != 0;
                before = last;
                last = chip.SlotOutput(Modulator);
            }
            Assert.That(moved, Is.EqualTo(feedback != 0));
        }

        [Test]
        public void Modulator_output_of_the_same_sample_moves_the_carrier()
        {
            YM3812 chip = Tone(0x20);
            Write(chip, 0x60 + Modulator, 0xF0);
            Write(chip, 0x20 + Modulator, 0x23);
            Write(chip, 0x40 + Modulator, 0x10);
            Write(chip, 0xB0, 0x12);
            chip.Tick();
            Write(chip, 0xB0, 0x32);
            chip.Tick();
            for (int i = 0; i < 500; i++)
            {
                chip.Tick();
                int phase = chip.SlotPhaseOut(Carrier) + chip.SlotOutput(Modulator);
                Assert.That(chip.SlotOutput(Carrier), Is.EqualTo(YM3812.OperatorOutput(phase, 0, 0)), $"sample {i}");
            }
        }

        // Multiple 0 is one half. Block 0 shifts out the F-number's lowest bit before the
        // multiplication and multiple 0 one more after it ("Phase Generator", 2011).
        [TestCase(1, 0, 0, 0)]
        [TestCase(1, 0, 15, 0)]
        [TestCase(3, 0, 0, 0)]
        [TestCase(3, 0, 15, 15)]
        [TestCase(5, 0, 0, 1)]
        [TestCase(5, 0, 3, 6)]
        [TestCase(5, 1, 0, 2)]
        [TestCase(5, 1, 3, 15)]
        [TestCase(0x3FF, 7, 15, (1023 * 64 * 15) & 0x7FFFF)]
        public void Phase_step_drops_bits_before_and_after_the_multiplication(int fnum, int block, int multiple, int step)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, (byte)multiple);
            Write(chip, 0xA0, (byte)fnum);
            Write(chip, 0xB0, (byte)((block << 2) | (fnum >> 8)));
            chip.Tick();
            Assert.That(chip.SlotPhase(Carrier), Is.EqualTo((uint)step));
            chip.Tick();
            Assert.That(chip.SlotPhase(Carrier), Is.EqualTo((uint)((2 * step) & 0x7FFFF)));
        }

        // ── Vibrato and tremolo ──────────────────────────────────────────

        // F-number 896 (top bits 111) and 256 (010); the change of the F-number at each of the
        // eight positions (carbon14, "Phase Generator", 2011-10-03; Vermaelen, 2015-12-01).
        [TestCase(896, true, new[] { 0, 3, 7, 3, 0, -3, -7, -3 })]
        [TestCase(896, false, new[] { 0, 1, 3, 1, 0, -1, -3, -1 })]
        [TestCase(256, true, new[] { 0, 1, 2, 1, 0, -1, -2, -1 })]
        [TestCase(256, false, new[] { 0, 0, 1, 0, 0, 0, -1, 0 })]
        [TestCase(127, true, new[] { 0, 0, 0, 0, 0, 0, 0, 0 })]
        public void Vibrato_changes_the_f_number_in_eight_positions_of_1024_samples(int fnum, bool deep, int[] changes)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0xBD, (byte)(deep ? 0x40 : 0x00));
            Write(chip, 0x20 + Carrier, 0x41);
            Write(chip, 0xA0, (byte)fnum);
            Write(chip, 0xB0, (byte)(0x10 | (fnum >> 8)));
            uint before = 0;
            for (int i = 0; i < 2 * 8192; i++)
            {
                chip.Tick();
                uint phase = chip.SlotPhase(Carrier);
                uint expected = (uint)((fnum + changes[(i >> 10) & 7]) * 8);
                Assert.That((phase - before) & 0x7FFFF, Is.EqualTo(expected), $"sample {i}");
                before = phase;
            }
        }

        [TestCase(true, 26)]
        [TestCase(false, 6)]
        public void Tremolo_is_a_triangle_of_13440_samples(bool deep, int depth)
        {
            // A wave that stands still near its peak, where each envelope step shows: the output
            // tells the tremolo. p.13 and p.20: 3.7 Hz, 4.8 dB or 1 dB; opl3, "AM LFO -
            // Tremolo", 2011-09-14: 0 for 448 samples, 26 for 192, all
            // others 256 on the way up and 256 on the way down.
            YM3812 chip = Tone(0x80);
            Write(chip, 0xBD, (byte)(deep ? 0x80 : 0x00));
            Tick(chip, 28);
            Write(chip, 0xA0, 0x00);
            Write(chip, 0xB0, 0x20);
            Tick(chip, 13440);
            int phase = chip.SlotPhaseOut(Carrier);
            var counts = new int[27];
            for (int i = 0; i < 13440; i++)
            {
                chip.Tick();
                int level = 0;
                while (level < 27 && YM3812.OperatorOutput(phase, 0, level) != chip.SlotOutput(Carrier))
                {
                    level++;
                }
                Assert.That(level, Is.LessThanOrEqualTo(depth), $"sample {i}");
                counts[level]++;
            }
            int each = deep ? 512 : 2048;
            for (int level = 1; level < depth; level++)
            {
                Assert.That(counts[level], Is.EqualTo(each), $"level {level}");
            }
            Assert.That(counts[0], Is.EqualTo(deep ? 448 : 1984));
            Assert.That(counts[depth], Is.EqualTo(deep ? 192 : 1216));
        }

        [Test]
        public void Envelope_steps_are_heard_one_sample_past_a_multiple_of_8_after_tremolo_steps()
        {
            // carbon14, "Envelopes", 2012-06-13, a YMF262. Two standing waves near their peaks:
            // channel 1 has tremolo and a level that stands still, channel 2 falls at rate 9.1,
            // whose steps are 8 and 16 samples long.
            YM3812 chip = Tone(0x80);
            Write(chip, 0xBD, 0x80);
            Write(chip, 0x41, 0x3F);
            Write(chip, 0xC1, 0x01);
            Write(chip, 0x20 + Carrier + 1, 0x31);
            Write(chip, 0x60 + Carrier + 1, 0xF9);
            Write(chip, 0x80 + Carrier + 1, 0xF0);
            Write(chip, 0xA1, 0x41);
            Write(chip, 0xB1, 0x32);
            Tick(chip, 28);
            Write(chip, 0xA0, 0x00);
            Write(chip, 0xB0, 0x20);
            Write(chip, 0xA1, 0x00);
            Write(chip, 0xB1, 0x21);
            Write(chip, 0x20 + Carrier + 1, 0x30);
            chip.Tick();
            int tremolo = chip.SlotOutput(Carrier);
            int falling = chip.SlotOutput(Carrier + 1);
            int tremoloStep = -1;
            int checkedSteps = 0;
            for (int i = 0; i < 3000; i++)
            {
                chip.Tick();
                if (chip.SlotOutput(Carrier) != tremolo)
                {
                    tremoloStep = i;
                    tremolo = chip.SlotOutput(Carrier);
                }
                if (chip.SlotOutput(Carrier + 1) != falling)
                {
                    falling = chip.SlotOutput(Carrier + 1);
                    if (tremoloStep >= 0)
                    {
                        Assert.That((i - tremoloStep) & 7, Is.EqualTo(1), $"sample {i}");
                        checkedSteps++;
                    }
                }
            }
            Assert.That(checkedSteps, Is.GreaterThan(50));
        }

        // ── Drums ────────────────────────────────────────────────────────

        [Test]
        public void High_hat_and_snare_drum_hear_the_measured_noise_three_steps_apart()
        {
            // Vermaelen, "YM2413 Rhythm mode", 2020-01-02, the 50 sample periods he recorded.
            const string highHat = "00011000110100100001001000110011000010110011001101";
            const string snareDrum = "10010001100000110111000101001100101101111111010011";

            // The order of his noise is fixed by x^23 + x^9 + 1, so 23 bits name the state.
            // Running the chip's own sequence to that state: the high hat hears every 18th bit,
            // and every sequence of 23 of them but all zeros comes up once in 8388607 samples.
            // Two bits three steps apart must come from the same place in it.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0xBD, 0x20);
            const int length = 2000;
            var hh = new int[length];
            var sd = new int[length];
            for (int i = 0; i < length; i++)
            {
                chip.Tick();
                hh[i] = chip.SlotPhaseOut(13) == 0x0D0 ? 1 : 0;
                sd[i] = chip.SlotPhaseOut(16) == 0x100 ? 1 : 0;
            }

            // Every later bit, and the snare drum's bits, as sums of the high hat's first 23.
            var recordedHighHat = new int[highHat.Length];
            var recordedSnare = new int[snareDrum.Length];
            for (int i = 0; i < highHat.Length; i++)
            {
                recordedHighHat[i] = highHat[i] - '0';
                recordedSnare[i] = snareDrum[i] - '0';
            }
            for (int i = 23; i < length; i++)
            {
                Assert.That(hh[i], Is.EqualTo(hh[i - 1] ^ hh[i - 8] ^ hh[i - 9] ^ hh[i - 23]), $"x^23+x^9+x^8+x+1, sample {i}");
            }
            for (int place = 0; place < recordedSnare.Length; place++)
            {
                uint terms = SumOfFirst23(hh, sd, place);
                int sum = 0;
                for (int i = 0; i < 23; i++)
                {
                    sum ^= ((terms >> i) & 1) != 0 ? recordedHighHat[i] : 0;
                }
                Assert.That(sum, Is.EqualTo(recordedSnare[place]), $"snare drum bit {place}");

                terms = SumOfFirst23(hh, hh, place);
                sum = 0;
                for (int i = 0; i < 23; i++)
                {
                    sum ^= ((terms >> i) & 1) != 0 ? recordedHighHat[i] : 0;
                }
                Assert.That(sum, Is.EqualTo(recordedHighHat[place]), $"high hat bit {place}");
            }
        }

        [Test]
        public void High_hat_and_cymbal_share_the_select_signal_of_five_phase_bits()
        {
            // Vermaelen, "YM2413 Rhythm mode"; the four high hat phases also carbon14, "Rhythm
            // mode", 2012-08-01. Slot 14 (index 13) and slot 18 (index 17) run at their own
            // speeds; their phases are worked out here beside the chip.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0xA7, 0x57);
            Write(chip, 0xB7, 0x09);
            Write(chip, 0x20 + 0x11, 0x01);
            Write(chip, 0xA8, 0x91);
            Write(chip, 0xB8, 0x0E);
            Write(chip, 0x20 + 0x15, 0x03);
            Write(chip, 0xBD, 0x20);
            int seen = 0;
            uint hatPhase = 0;
            uint cymbalPhase = 0;
            int cymbalBefore = 0;
            for (int i = 0; i < 20000; i++)
            {
                int hat = (int)(hatPhase >> 9);
                int cymbal = (int)(cymbalPhase >> 9);
                chip.Tick();

                int phase = chip.SlotPhaseOut(13);
                if (Select(hat, cymbalBefore) == 0)
                {
                    Assert.That(phase == 0x034 || phase == 0x0D0, Is.True, $"sample {i}: {phase:X3}");
                }
                else
                {
                    Assert.That(phase == 0x234 || phase == 0x2D0, Is.True, $"sample {i}: {phase:X3}");
                }
                seen |= phase == 0x034 ? 1 : phase == 0x0D0 ? 2 : phase == 0x234 ? 4 : 8;
                Assert.That(chip.SlotPhaseOut(17) >> 9, Is.EqualTo(Select(hat, cymbal)), $"cymbal, sample {i}");

                int snare = chip.SlotPhaseOut(16);
                Assert.That(snare >> 9, Is.EqualTo(hat >> 8 & 1), $"snare drum half, sample {i}");
                Assert.That(snare & 0xFF, Is.EqualTo(0));

                cymbalBefore = cymbal;
                hatPhase = chip.SlotPhase(13);
                cymbalPhase = chip.SlotPhase(17);
            }
            Assert.That(seen, Is.EqualTo(15), "all four high hat phases");
        }

        // ── Helpers ──────────────────────────────────────────────────────

        private static int Select(int hat, int cymbal)
        {
            bool first = ((hat >> 7) & 1) != ((hat >> 2) & 1);
            bool second = ((hat >> 3) & 1) != ((cymbal >> 5) & 1);
            bool third = ((cymbal >> 3) & 1) != ((cymbal >> 5) & 1);
            return first || second || third ? 1 : 0;
        }

        // Which of 23 bits in a row of "source" add up (exclusive OR) to the bit of "target"
        // that is "place" samples after the first of them, wherever the row starts. Solved from
        // the chip's own output by elimination.
        private static uint SumOfFirst23(int[] source, int[] target, int place)
        {
            var rows = new uint[23];
            int known = 0;
            for (int start = 0; known < 23 && start < source.Length - place - 23; start++)
            {
                uint row = 0;
                for (int i = 0; i < 23; i++)
                {
                    row |= (uint)source[start + i] << i;
                }
                row |= (uint)target[start + place] << 23;
                for (int i = 0; i < 23; i++)
                {
                    if (((row >> i) & 1) == 0)
                    {
                        continue;
                    }
                    if (rows[i] == 0)
                    {
                        rows[i] = row;
                        known++;
                        break;
                    }
                    row ^= rows[i];
                }
            }
            Assert.That(known, Is.EqualTo(23));
            uint terms = 0;
            for (int i = 22; i >= 0; i--)
            {
                uint bit = rows[i] >> 23;
                for (int j = i + 1; j < 23; j++)
                {
                    bit ^= (rows[i] >> j) & (terms >> j) & 1;
                }
                terms |= (bit & 1) << i;
            }
            return terms;
        }

        private static int AttackSamples(int attackRate, int blockAndFnum, bool ksr, bool noteSelect)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x08, (byte)(noteSelect ? 0x40 : 0x00));
            Write(chip, 0x20 + Carrier, (byte)(ksr ? 0x10 : 0x00));
            Write(chip, 0x60 + Carrier, (byte)(attackRate << 4));
            chip.Tick();
            Write(chip, 0xB0, (byte)(0x20 | blockAndFnum));
            int samples = 0;
            while (chip.SlotEnvelope(Carrier) != 0 && samples < LongestWait)
            {
                chip.Tick();
                samples++;
            }
            return samples;
        }

        // Channel 1's carrier with the attack or the decay at a rate 4 to 63 after key scaling:
        // KSR 1 and a key scaling number equal to the low two bits.
        private static YM3812 SlotWithRate(int rate, bool attack)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, 0x30);
            Write(chip, 0x60 + Carrier, (byte)(attack ? (rate >> 2) << 4 : 0xF0 | (rate >> 2)));
            Write(chip, 0x80 + Carrier, 0xF0);
            return chip;
        }

        private static void KeyOn(YM3812 chip, int rate)
        {
            Write(chip, 0xB0, (byte)(0x20 | ((rate & 2) << 1) | (rate & 1)));
        }

        // 440 Hz on channel 1's carrier at full level, held, the modulator silent. Flags go into
        // register 20; flag 20 (EG-TYP, always set there) also asks for the FM connection.
        private static YM3812 Tone(byte flags)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x40 + Modulator, 0x3F);
            Write(chip, 0xC0, (byte)((flags & 0x20) != 0 ? 0x00 : 0x01));
            Write(chip, 0x20 + Carrier, (byte)(0x21 | flags));
            Write(chip, 0x60 + Carrier, 0xF0);
            Write(chip, 0x80 + Carrier, 0x00);
            Write(chip, 0xA0, 0x41);
            Write(chip, 0xB0, 0x32);
            return chip;
        }

        private static void TickUntilLevel(YM3812 chip, int level)
        {
            for (int i = 0; i < LongestWait && chip.SlotEnvelope(Carrier) != level; i++)
            {
                chip.Tick();
            }
            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(level), "the envelope never got to the level");
        }

        private static void Write(YM3812 chip, int register, int value)
        {
            chip.Write(false, (byte)register);
            chip.Write(true, (byte)value);
        }

        private static void Tick(YM3812 chip, int samples)
        {
            for (int i = 0; i < samples; i++)
            {
                chip.Tick();
            }
        }
    }
}
