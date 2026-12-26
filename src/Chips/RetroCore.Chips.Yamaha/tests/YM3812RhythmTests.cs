//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.Chips.Yamaha.Tests
{
    /// <summary>
    /// The YM3812's rhythm mode (manual p.20, Table 3-9) and composite sine speech mode
    /// (manual p.9 and p.11).
    /// </summary>
    /// <remarks>
    /// Slots are numbered from 0 here; the manual numbers them from 1. The drums: bass drum
    /// 12 and 15, high hat 13, tom tom 14, snare drum 16, top cymbal 17.
    /// </remarks>
    [TestFixture]
    public class YM3812RhythmTests
    {
        private const int Release = 3;

        [Test]
        public void Drum_bits_key_their_slots_only_in_rhythm_mode()
        {
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x10);   // bass drum modulator (slot 12, offset 10)
            FastAttack(chip, 0x13);   // bass drum carrier (slot 15, offset 13)

            Write(chip, 0xBD, 0x10);  // BD key, rhythm mode off
            chip.Tick();
            Assert.That(chip.SlotEnvelope(12), Is.EqualTo(0x1FF), "without R the drum bits do nothing");

            Write(chip, 0xBD, 0x30);  // R + BD
            chip.Tick();
            Assert.That(chip.SlotEnvelope(12), Is.EqualTo(0), "bass drum: slot 13 of the manual");
            Assert.That(chip.SlotEnvelope(15), Is.EqualTo(0), "bass drum: slot 16 of the manual");
        }

        [TestCase(0x01, 13)]   // HH
        [TestCase(0x02, 17)]   // TOP-CY
        [TestCase(0x04, 14)]   // TOM
        [TestCase(0x08, 16)]   // SD
        public void Each_drum_bit_keys_its_slot(int bit, int slot)
        {
            var chip = new YM3812();
            chip.Reset();
            for (int offset = 0x10; offset <= 0x15; offset++)
            {
                FastAttack(chip, offset);
            }

            Write(chip, 0xBD, 0x20 | bit);
            chip.Tick();

            for (int s = 12; s < 18; s++)
            {
                int expected = s == slot ? 0 : 0x1FF;
                Assert.That(chip.SlotEnvelope(s), Is.EqualTo(expected), $"slot {s}");
            }
        }

        [Test]
        public void Leaving_rhythm_mode_lets_the_drum_keys_go()
        {
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x14);
            Write(chip, 0xBD, 0x24);  // R + TOM
            Tick(chip, 3);

            Write(chip, 0xBD, 0x04);  // R off, TOM bit still set
            chip.Tick();

            Assert.That(chip.SlotEnvelopeState(14), Is.EqualTo(Release));
        }

        [Test]
        public void Drum_phases_are_built_from_the_select_bit_and_the_noise()
        {
            // F-number 0 on channels 8 and 9: slots 13 and 17 never move, so the select bit is
            // 0, the top cymbal's phase is 0x080 and the high hat's is 0x0D0 or 0x034 by the
            // noise; the snare drum's is 0x000 or 0x100 by the noise.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0xBD, 0x20);

            bool sawD0 = false;
            bool saw34 = false;
            bool sawSnare0 = false;
            bool sawSnare100 = false;
            for (int i = 0; i < 200; i++)
            {
                chip.Tick();
                Assert.That(chip.SlotPhaseOut(17), Is.EqualTo(0x080), "top cymbal");
                int hh = chip.SlotPhaseOut(13);
                Assert.That(hh == 0x0D0 || hh == 0x034, Is.True, $"high hat phase {hh:X3}");
                sawD0 |= hh == 0x0D0;
                saw34 |= hh == 0x034;
                int sd = chip.SlotPhaseOut(16);
                Assert.That(sd == 0x000 || sd == 0x100, Is.True, $"snare drum phase {sd:X3}");
                sawSnare0 |= sd == 0x000;
                sawSnare100 |= sd == 0x100;
            }
            Assert.That(sawD0 && saw34, Is.True, "the noise moves the high hat between its two phases");
            Assert.That(sawSnare0 && sawSnare100, Is.True, "the noise moves the snare drum between its two phases");
        }

        [Test]
        public void Without_rhythm_mode_the_drum_slots_keep_their_own_phase()
        {
            var chip = new YM3812();
            chip.Reset();
            chip.Tick();

            Assert.That(chip.SlotPhaseOut(17), Is.EqualTo(0));
            Assert.That(chip.SlotPhaseOut(13), Is.EqualTo(0));
        }

        [Test]
        public void Tom_tom_is_heard_twice_and_channel_9_melody_is_not_heard()
        {
            // Tom tom alone on slot 14 (channel 9's modulator) at full level: the drum is added
            // twice, so the peak is near 2 x 4084.
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x12);
            Write(chip, 0x20 + 0x12, 0x21);
            Write(chip, 0xA8, 0x41);
            Write(chip, 0xB8, 0x10 | 0x02);
            Write(chip, 0xBD, 0x24);

            Assert.That(Peak(chip), Is.GreaterThan(8000));
        }

        [Test]
        public void Tom_tom_takes_no_feedback_in_rhythm_mode()
        {
            // The same tom tom with FB = 7 and FB = 0 on channel 9 sounds the same as a drum;
            // the same slot as a melody modulator does not.
            Assert.That(TomTomOutputs(0x0E, rhythm: true), Is.EqualTo(TomTomOutputs(0x00, rhythm: true)));
            Assert.That(TomTomOutputs(0x0F, rhythm: false), Is.Not.EqualTo(TomTomOutputs(0x01, rhythm: false)));
        }

        [Test]
        public void Bass_drum_in_parallel_connection_leaves_out_its_modulator()
        {
            // Modulator loud, carrier silent, C6 D0 = 1: in melody mode the modulator would be
            // heard; as the bass drum only the carrier is.
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x10);
            Write(chip, 0x20 + 0x10, 0x21);
            Write(chip, 0x40 + 0x13, 0x3F);
            Write(chip, 0xC6, 0x01);
            Write(chip, 0xA6, 0x41);
            Write(chip, 0xB6, 0x10 | 0x02);
            Write(chip, 0xBD, 0x30);

            Assert.That(Peak(chip), Is.LessThan(64));
        }

        [Test]
        public void Timer_1_overflow_in_speech_mode_keys_every_slot_for_one_sample()
        {
            // "When an overflow occurs in this mode, all slots are set to Key-ON (voicing), and
            // then immediately to Key-OFF" (p.9).
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x03);
            FastAttack(chip, 0x15);
            Write(chip, 0x08, 0x80);  // CSM
            Write(chip, 0x02, 0xFF);
            Write(chip, 0x04, 0x01);  // ST1: one count, 4 sample periods

            Tick(chip, 3);
            Assert.That(chip.SlotEnvelope(3), Is.EqualTo(0x1FF));

            chip.Tick();
            Assert.That(chip.SlotEnvelope(3), Is.EqualTo(0), "keyed on: rate 15 attack");
            Assert.That(chip.SlotEnvelope(17), Is.EqualTo(0), "every slot");

            chip.Tick();
            Assert.That(chip.SlotEnvelopeState(3), Is.EqualTo(Release), "and let go");
        }

        [Test]
        public void Timer_1_overflow_without_speech_mode_keys_nothing()
        {
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x03);
            Write(chip, 0x02, 0xFF);
            Write(chip, 0x04, 0x01);

            Tick(chip, 8);

            Assert.That(chip.SlotEnvelope(3), Is.EqualTo(0x1FF));
        }

        // 200 samples of a full-level tom tom on slot 14 with register C8 set to c8 (in melody
        // mode the slot is channel 9's modulator, heard through the parallel connection).
        private static int[] TomTomOutputs(int c8, bool rhythm)
        {
            var chip = new YM3812();
            chip.Reset();
            FastAttack(chip, 0x12);
            Write(chip, 0x20 + 0x12, 0x21);
            Write(chip, 0x40 + 0x15, 0x3F);
            Write(chip, 0xC8, c8);
            Write(chip, 0xA8, 0x41);
            Write(chip, 0xB8, rhythm ? 0x12 : 0x32);
            Write(chip, 0xBD, rhythm ? 0x24 : 0x00);
            var outputs = new int[200];
            for (int i = 0; i < outputs.Length; i++)
            {
                chip.Tick();
                outputs[i] = chip.LastOutput;
            }
            return outputs;
        }

        // Attack rate 15 and SL 0 on the slot at a register offset.
        private static void FastAttack(YM3812 chip, int offset)
        {
            Write(chip, 0x60 + offset, 0xF0);
            Write(chip, 0x80 + offset, 0x00);
        }

        private static int Peak(YM3812 chip)
        {
            int peak = 0;
            for (int i = 0; i < 300; i++)
            {
                chip.Tick();
                peak = Math.Max(peak, Math.Abs(chip.LastOutput));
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
    }
}
