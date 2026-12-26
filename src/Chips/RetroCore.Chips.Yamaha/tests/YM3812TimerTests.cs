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
    /// The YM3812's two timers, its status byte and its IRQ pin, as the YM3812 Application
    /// Manual (catalog LSI-2438124, 1994) describes them on pages 9, 10 and 23.
    /// </summary>
    [TestFixture]
    public class YM3812TimerTests
    {
        [Test]
        public void Status_reads_06h_after_reset()
        {
            // No flags set, and D4-D0 = 00110: Creative's Sound Blaster Series Hardware
            // Programming Guide (p.xii) says a card with the two-operator FM chip returns 06h at
            // port 388h.
            var chip = new YM3812();
            chip.Reset();

            Assert.That(chip.ReadStatus(), Is.EqualTo(0x06));
            Assert.That(chip.IrqAsserted, Is.False);
        }

        [Test]
        public void Timer1_with_preset_FF_overflows_after_one_count_of_80_microseconds()
        {
            // Tov = (256 - N1) * 0.08 ms (p.9): N1 = FF is one count, 4 sample periods.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x02, 0xFF);
            Write(chip, 0x04, 0x01);   // ST1

            Tick(chip, 3);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0x06), "3 sample periods are less than one count");
            Tick(chip, 1);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0xC6), "IRQ and the timer 1 flag (p.23)");
            Assert.That(chip.IrqAsserted, Is.True);
        }

        [Test]
        public void Timer2_with_preset_FF_overflows_after_one_count_of_320_microseconds()
        {
            // Tov = (256 - N2) * 0.32 ms (p.10): one count is 16 sample periods.
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x03, 0xFF);
            Write(chip, 0x04, 0x02);   // ST2

            Tick(chip, 15);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0x06));
            Tick(chip, 1);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0xA6), "IRQ and the timer 2 flag");
        }

        [Test]
        public void Timer1_period_is_256_minus_the_preset_counts_and_the_preset_reloads()
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x02, 0xF0);   // 16 counts = 64 sample periods
            Write(chip, 0x04, 0x01);

            Tick(chip, 63);
            Assert.That(chip.ReadStatus() & 0x40, Is.EqualTo(0));
            Tick(chip, 1);
            Assert.That(chip.ReadStatus() & 0x40, Is.EqualTo(0x40));

            // Clear the flag; the preset was loaded again at the overflow, so the next one is
            // another 64 sample periods later.
            Write(chip, 0x04, 0x80);
            Tick(chip, 63);
            Assert.That(chip.ReadStatus() & 0x40, Is.EqualTo(0));
            Tick(chip, 1);
            Assert.That(chip.ReadStatus() & 0x40, Is.EqualTo(0x40));
        }

        [Test]
        public void Irq_reset_clears_both_flags_and_leaves_the_rest_of_register_04_alone()
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x02, 0xFF);
            Write(chip, 0x03, 0xFF);
            Write(chip, 0x04, 0x03);
            Tick(chip, 16);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0xE6));

            // D7 set: "the data of D0-D6 is ignored" (p.10), so ST1 and ST2 stay set.
            Write(chip, 0x04, 0x80);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0x06));
            Assert.That(chip.IrqAsserted, Is.False);
            Assert.That(chip.PeekRegister(0x04), Is.EqualTo(0x03));
            Tick(chip, 4);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0xC6), "timer 1 kept running");
        }

        [Test]
        public void Masked_timer_never_sets_its_flag_but_keeps_counting()
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x02, 0xFF);
            Write(chip, 0x04, 0x41);   // MASK T1 + ST1

            Tick(chip, 8);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0x06), "the flag is masked, always 0 (p.10)");
            Assert.That(chip.IrqAsserted, Is.False);

            Write(chip, 0x04, 0x01);   // unmask, still running
            Tick(chip, 4);
            Assert.That(chip.ReadStatus(), Is.EqualTo(0xC6));
        }

        [Test]
        public void Stopped_timer_does_not_count()
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x02, 0xFF);

            Tick(chip, 64);

            Assert.That(chip.ReadStatus(), Is.EqualTo(0x06), "ST1 = 0: Timer 1 does not operate (p.10)");
        }

        [Test]
        public void Irq_event_follows_the_pin()
        {
            var chip = new YM3812();
            chip.Reset();
            int changes = 0;
            bool last = false;
            chip.OnIrqChanged += asserted =>
            {
                changes++;
                last = asserted;
            };
            Write(chip, 0x02, 0xFF);
            Write(chip, 0x04, 0x01);
            Tick(chip, 4);
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(last, Is.True);

            Write(chip, 0x04, 0x80);
            Assert.That(changes, Is.EqualTo(2));
            Assert.That(last, Is.False);
        }

        [Test]
        public void Reset_clears_every_register()
        {
            var chip = new YM3812();
            chip.Reset();
            Write(chip, 0x20, 0x21);
            Write(chip, 0xB0, 0x31);

            chip.Reset();

            Assert.That(chip.PeekRegister(0x20), Is.EqualTo(0));
            Assert.That(chip.PeekRegister(0xB0), Is.EqualTo(0));
        }

        private static void Write(YM3812 chip, byte register, byte value)
        {
            chip.Write(false, register);
            chip.Write(true, value);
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
