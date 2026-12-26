//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Yamaha.Tests
{
    /// <summary>
    /// The YM3812's sound: the operator ROMs, the phase generator, the four waves, the key
    /// scale level, the envelope times and the output format, each against a figure Yamaha's
    /// YM3812 Application Manual (catalog LSI-2438124, 1994) prints.
    /// </summary>
    [TestFixture]
    public class YM3812SoundTests
    {
        // Slot 1 (the modulator of channel 1) uses register offset 00; slot 4 (its carrier) 03.
        private const int Modulator = 0;
        private const int Carrier = 3;

        // ── The two ROMs (die report, Niemitalo and Gambrell) ────────────

        [Test]
        public void Log_sine_rom_has_the_words_read_off_the_die()
        {
            Assert.That(YM3812Tables.LogSin[0], Is.EqualTo(0x859), "the first word of the log-sine ROM");
            Assert.That(YM3812Tables.LogSin[255], Is.EqualTo(0x000), "the peak of the sine is no attenuation");
        }

        [Test]
        public void Exponent_rom_has_the_words_read_off_the_die()
        {
            Assert.That(YM3812Tables.Exponent[0], Is.EqualTo(0x000));
            Assert.That(YM3812Tables.Exponent[255], Is.EqualTo(0x3FA), "the last word of the exponent ROM");
        }

        // ── Operator and waves (p.21, Table 3-10) ────────────────────────

        [Test]
        public void Sine_peak_at_full_level_is_4084_and_6_dB_down_halves_it()
        {
            // Phase 0x100 is the top of the sine. One envelope step is 0.1875 dB, so 32 steps
            // are 6 dB: half the amplitude.
            Assert.That(YM3812.OperatorOutput(0x100, 0, 0), Is.EqualTo(4084));
            Assert.That(YM3812.OperatorOutput(0x100, 0, 32), Is.EqualTo(2042));
        }

        [Test]
        public void Four_waves_follow_table_3_10()
        {
            // The bottom of the cycle (phase 0x300) and the top (0x100).
            Assert.That(YM3812.OperatorOutput(0x300, 0, 0), Is.LessThan(-4000), "sine: the negative half");
            Assert.That(YM3812.OperatorOutput(0x300, 1, 0), Is.EqualTo(0), "half sine: the negative half is silent");
            Assert.That(YM3812.OperatorOutput(0x300, 2, 0), Is.EqualTo(4084), "absolute sine: the negative half turned up");
            Assert.That(YM3812.OperatorOutput(0x0FF, 3, 0), Is.EqualTo(4084), "quarter pulses: the rising quarter reaches the top");
            Assert.That(YM3812.OperatorOutput(0x100, 3, 0), Is.EqualTo(0), "quarter pulses: then silence");
            Assert.That(YM3812.OperatorOutput(0x2FF, 3, 0), Is.EqualTo(4084), "quarter pulses: twice a cycle");
        }

        [Test]
        public void Wave_select_works_only_while_register_01_bit_5_is_set()
        {
            // "The D5 bit ... The output waveform can be controlled by setting this bit to 1" (p.10).
            YM3812 chip = ToneOnCarrier();
            Write(chip, 0xE3, 0x01);   // carrier: half sine

            Assert.That(LowestOutput(chip), Is.LessThan(-1000), "D5 = 0: the YM3526 sine, negative half and all");

            Write(chip, 0x01, 0x20);
            Assert.That(LowestOutput(chip), Is.GreaterThanOrEqualTo(-1), "D5 = 1: the half sine of WS = 1");
        }

        // ── Phase generator (p.17-18) ────────────────────────────────────

        [Test]
        public void A440_is_fnum_577_block_4_and_steps_577_times_8_a_sample()
        {
            // Table 3-7-1 gives F-NUM 577 for A at block 4; dP = F-NUM x 2^(BLOCK-1) x MULTI.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, 0x01);   // MULTI 1
            Write(chip, 0xA0, 0x41);
            Write(chip, 0xB0, 0x10 | 0x02);      // block 4, F-NUM bits 9-8 = 10 (577 = 0x241)

            chip.Tick();
            Assert.That(chip.SlotPhase(Carrier), Is.EqualTo(577u * 8u));
            chip.Tick();
            Assert.That(chip.SlotPhase(Carrier), Is.EqualTo(577u * 16u));

            // 2^19 phase steps are one cycle; at the 50 kHz sample rate of a 3.6 MHz clock
            // that is 440 Hz to within the F-number's resolution.
            double hz = 577.0 * 8.0 / 524288.0 * 50000.0;
            Assert.That(hz, Is.EqualTo(440.0).Within(1.0));
        }

        [Test]
        public void Multiple_zero_is_half_and_fifteen_is_fifteen()
        {
            // Table 3-1: MULTI 0 = 1/2, F = 15.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Modulator, 0x00);
            Write(chip, 0x20 + Carrier, 0x0F);
            Write(chip, 0xA0, 0x41);
            Write(chip, 0xB0, 0x10 | 0x02);

            chip.Tick();

            Assert.That(chip.SlotPhase(Modulator), Is.EqualTo(577u * 4u));
            Assert.That(chip.SlotPhase(Carrier), Is.EqualTo(577u * 8u * 15u));
        }

        // ── Key scale level (p.14, Tables 3-4 and 3-5) ───────────────────

        [Test]
        public void Key_scale_level_at_3_dB_per_octave_is_table_3_5()
        {
            // Table 3-5 in dB, rows by block, columns by the top four F-number bits.
            double[,] table =
            {
                { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.750, 1.125, 1.500, 1.875, 2.250, 2.625, 3.000 },
                { 0, 0, 0, 0, 0, 1.125, 1.875, 2.625, 3.000, 3.750, 4.125, 4.500, 4.875, 5.250, 5.625, 6.000 },
                { 0, 0, 0, 1.875, 3.000, 4.125, 4.875, 5.625, 6.000, 6.750, 7.125, 7.500, 7.875, 8.250, 8.625, 9.000 },
                { 0, 0, 3.000, 4.875, 6.000, 7.125, 7.875, 8.625, 9.000, 9.750, 10.125, 10.500, 10.875, 11.250, 11.625, 12.000 },
                { 0, 3.000, 6.000, 7.875, 9.000, 10.125, 10.875, 11.625, 12.000, 12.750, 13.125, 13.500, 13.875, 14.250, 14.625, 15.000 },
                { 0, 6.000, 9.000, 10.875, 12.000, 13.125, 13.875, 14.625, 15.000, 15.750, 16.125, 16.500, 16.875, 17.250, 17.625, 18.000 },
                { 0, 9.000, 12.000, 13.875, 15.000, 16.125, 16.875, 17.625, 18.000, 18.750, 19.125, 19.500, 19.875, 20.250, 20.625, 21.000 },
            };
            for (int block = 0; block < 8; block++)
            {
                for (int column = 0; column < 16; column++)
                {
                    int fnum = column << 6;
                    double db = YM3812.KeyScaleAttenuation(fnum, block, 1) * 0.1875;
                    Assert.That(db, Is.EqualTo(table[block, column]), $"block {block}, F-number top bits {column}");
                }
            }
        }

        [Test]
        public void Key_scale_level_codes_follow_table_3_4()
        {
            // 00 = 0, 01 = 3 dB/oct, 10 = 1.5 dB/oct (half), 11 = 6 dB/oct (twice).
            int fnum = 15 << 6;
            Assert.That(YM3812.KeyScaleAttenuation(fnum, 7, 0) * 0.1875, Is.EqualTo(0.0));
            Assert.That(YM3812.KeyScaleAttenuation(fnum, 7, 1) * 0.1875, Is.EqualTo(21.0));
            Assert.That(YM3812.KeyScaleAttenuation(fnum, 7, 2) * 0.1875, Is.EqualTo(10.5));
            Assert.That(YM3812.KeyScaleAttenuation(fnum, 7, 3) * 0.1875, Is.EqualTo(42.0));
        }

        // ── Envelope times (p.16, Table 3-6) ─────────────────────────────

        // Attack, 0 dB - 96 dB column, at 3.6 MHz (one sample = 20 microseconds).
        [TestCase(14, 3, 0.20)]
        [TestCase(14, 0, 0.38)]
        [TestCase(13, 0, 0.70)]
        [TestCase(12, 2, 0.92)]
        [TestCase(12, 0, 1.40)]
        [TestCase(11, 0, 2.76)]
        [TestCase(10, 0, 5.52)]
        [TestCase(6, 0, 88.32)]
        [TestCase(4, 0, 353.28)]
        public void Attack_time_matches_table_3_6(int rm, int rl, double milliseconds)
        {
            YM3812 chip = SlotWithRate(rm, rl, attack: true);
            Write(chip, 0xB0, 0x20 | BlockForRateLow(rl));

            int samples = 0;
            while (chip.SlotEnvelope(Carrier) != 0)
            {
                chip.Tick();
                samples++;
                Assert.That(samples, Is.LessThan(10_000_000), "the attack never ended");
            }
            AssertTime(samples, milliseconds);
        }

        [Test]
        public void Attack_rate_15_takes_no_time()
        {
            // Table 3-6: 15.0 to 15.3 are all 0.00 ms.
            YM3812 chip = SlotWithRate(15, 0, attack: true);
            Write(chip, 0xB0, 0x20);

            chip.Tick();

            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(0));
        }

        // Decay, 0 dB - 96 dB column. The column's times are the time to fall 480 steps of
        // the envelope (480 x 0.1875 dB = 90 dB; see the BUGS row on the YM3812).
        [TestCase(15, 0, 2.40)]
        [TestCase(14, 3, 2.74)]
        [TestCase(14, 0, 4.80)]
        [TestCase(13, 0, 9.60)]
        [TestCase(12, 1, 15.36)]
        [TestCase(12, 0, 19.20)]
        [TestCase(11, 0, 38.36)]
        [TestCase(10, 0, 76.72)]
        [TestCase(6, 0, 1227.52)]
        [TestCase(4, 0, 4910.08)]
        public void Decay_time_matches_table_3_6(int rm, int rl, double milliseconds)
        {
            YM3812 chip = SlotWithRate(rm, rl, attack: false);
            Write(chip, 0xB0, 0x20 | BlockForRateLow(rl));
            int guard = 0;
            while (chip.SlotEnvelopeState(Carrier) != 1)
            {
                chip.Tick();
                Assert.That(++guard, Is.LessThan(100), "the instant attack did not end");
            }

            int samples = 0;
            while (chip.SlotEnvelope(Carrier) < 480)
            {
                chip.Tick();
                samples++;
                Assert.That(samples, Is.LessThan(10_000_000), "the decay never reached 480 steps");
            }
            AssertTime(samples, milliseconds);
        }

        [Test]
        public void Rate_0_does_not_move_the_envelope()
        {
            // "There is no change in the envelope when the rate is 0" (Table 3-6 note).
            YM3812 chip = SlotWithRate(1, 0, attack: true);
            Write(chip, 0x60 + Carrier, 0x00);   // AR = 0
            Write(chip, 0xB0, 0x20);

            Tick(chip, 100_000);

            Assert.That(chip.SlotEnvelope(Carrier), Is.EqualTo(0x1FF));
        }

        [Test]
        public void Continuing_sound_holds_the_sustain_level_and_diminishing_sound_falls_past_it()
        {
            // EG-TYP 1 holds SL until key off; EG-TYP 0 goes on with the release rate (p.12).
            YM3812 held = SustainSetup(continuing: true);
            YM3812 falling = SustainSetup(continuing: false);

            Tick(held, 20_000);
            Tick(falling, 20_000);

            Assert.That(held.SlotEnvelope(Carrier) >> 4, Is.EqualTo(4), "SL 4 = 12 dB, held");
            Assert.That(falling.SlotEnvelope(Carrier), Is.EqualTo(0x1FF), "no sustain: fell to the bottom");
        }

        // ── Output format (p.22, Fig. 3-4) ───────────────────────────────

        [TestCase(0x4000, 7)]
        [TestCase(0x2000, 6)]
        [TestCase(0x1000, 5)]
        [TestCase(0x0800, 4)]
        [TestCase(0x0400, 3)]
        [TestCase(0x0200, 2)]
        [TestCase(0x01FF, 1)]
        [TestCase(0x0000, 1)]
        [TestCase(-1, 1)]
        [TestCase(-0x200, 1)]
        [TestCase(-0x201, 2)]
        [TestCase(-0x4001, 7)]
        public void Exponent_is_7_minus_the_run_after_the_sign(int value, int exponent)
        {
            YM3812.EncodeOutput(value, out int s, out int mantissa);

            Assert.That(s, Is.EqualTo(exponent));
            Assert.That(mantissa >> 9, Is.EqualTo(value >= 0 ? 1 : 0), "the sign bit is 1 for a positive value (offset binary)");
        }

        [Test]
        public void Output_keeps_ten_significant_bits_and_rounds_down()
        {
            for (int value = -32768; value <= 32767; value++)
            {
                YM3812.EncodeOutput(value, out int exponent, out int mantissa);
                int dropped = exponent >= 2 ? exponent - 2 : 0;
                int expected = (value >> dropped) << dropped;
                Assert.That(YM3812.DecodeOutput(exponent, mantissa), Is.EqualTo(expected), $"value {value}");
            }
        }

        // ── Connection (p.19) and output to the mixer ────────────────────

        [Test]
        public void Parallel_connection_adds_the_modulator_to_the_output()
        {
            // Modulator at full level, carrier silent (TL 63 and attack rate 0).
            YM3812 fm = TwoSlots(parallel: false);
            YM3812 parallel = TwoSlots(parallel: true);

            Assert.That(PeakOutput(fm), Is.LessThan(64), "FM: only the silent carrier is heard");
            Assert.That(PeakOutput(parallel), Is.GreaterThan(3000), "parallel: the modulator is heard too");
        }

        [Test]
        public void Chip_pushes_samples_at_the_mixer_rate()
        {
            var chip = new YM3812();
            chip.Reset();
            var mixer = new CountingMixer(44100);
            chip.RegisterWithSoundMixer(mixer);

            // One second at 3.6 MHz is 50000 sample periods.
            Tick(chip, 50000);

            Assert.That(mixer.Count, Is.EqualTo(44100));
        }

        // ── Helpers ──────────────────────────────────────────────────────

        private static void AssertTime(int samples, double milliseconds)
        {
            // Within 4 samples, or 0.1 % of a long time: where the free-running envelope timer
            // stands at key on moves the end by a sample or two.
            double expected = milliseconds * 50.0;
            double allowed = Math.Max(4.0, expected * 0.001);
            Assert.That((double)samples, Is.EqualTo(expected).Within(allowed),
                $"{samples} samples = {samples / 50.0:F2} ms, Table 3-6 says {milliseconds} ms");
        }

        // A carrier slot whose attack (or decay) rate after key scaling is RM.RL; the other
        // rates are chosen so only that one is measured. Rks = RL with KSR = 1 and a key scale
        // number of RL (block = RL / 2, F-number bit 8 = RL odd).
        private static YM3812 SlotWithRate(int rm, int rl, bool attack)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, 0x30);                                  // EG-TYP, KSR
            Write(chip, 0x60 + Carrier, (byte)(attack ? (rm << 4) : (0xF0 | rm)));
            Write(chip, 0x80 + Carrier, 0xF0);                                  // SL 15 (93 dB)
            Write(chip, 0xA0, 0x00);
            Write(chip, 0xB0, BlockForRateLow(rl));
            return chip;
        }

        private static byte BlockForRateLow(int rl)
        {
            return (byte)(((rl >> 1) << 2) | (rl & 1));
        }

        private static YM3812 SustainSetup(bool continuing)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Carrier, (byte)(continuing ? 0x20 : 0x00));
            Write(chip, 0x60 + Carrier, 0xFC);   // AR 15, DR 12
            Write(chip, 0x80 + Carrier, 0x4C);   // SL 4, RR 12
            Write(chip, 0xB0, 0x20);
            return chip;
        }

        // Channel 1 with a slow tone on its carrier at full level (FM connection, the
        // modulator silent).
        private static YM3812 ToneOnCarrier()
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x40 + Modulator, 0x3F);
            Write(chip, 0x20 + Carrier, 0x21);
            Write(chip, 0x60 + Carrier, 0xF0);
            Write(chip, 0x80 + Carrier, 0x00);
            Write(chip, 0xA0, 0x41);
            Write(chip, 0xB0, 0x20 | 0x10 | 0x02);
            return chip;
        }

        private static YM3812 TwoSlots(bool parallel)
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20 + Modulator, 0x21);
            Write(chip, 0x60 + Modulator, 0xF0);
            Write(chip, 0x20 + Carrier, 0x21);
            Write(chip, 0x40 + Carrier, 0x3F);
            Write(chip, 0xC0, (byte)(parallel ? 0x01 : 0x00));
            Write(chip, 0xA0, 0x41);
            Write(chip, 0xB0, 0x20 | 0x10 | 0x02);
            return chip;
        }

        // The lowest output over two cycles of the 440 Hz tone (about 114 samples a cycle).
        private static int LowestOutput(YM3812 chip)
        {
            int lowest = int.MaxValue;
            for (int i = 0; i < 300; i++)
            {
                chip.Tick();
                if (chip.LastOutput < lowest)
                {
                    lowest = chip.LastOutput;
                }
            }
            return lowest;
        }

        private static int PeakOutput(YM3812 chip)
        {
            int peak = 0;
            for (int i = 0; i < 300; i++)
            {
                chip.Tick();
                int magnitude = Math.Abs(chip.LastOutput);
                if (magnitude > peak)
                {
                    peak = magnitude;
                }
            }
            return peak;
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

        // A mixer that only counts what it is given.
        private sealed class CountingMixer : ISoundMixer
        {
            public CountingMixer(int sampleRate)
            {
                SampleRate = sampleRate;
            }

            public int SampleRate { get; }

            public int Count { get; private set; }

            public void PushSample(ISoundChip chip, float sample)
            {
                Count++;
            }

            public void Render(float[] outputBuffer, int offset, int frameCount)
            {
            }
        }
    }
}
