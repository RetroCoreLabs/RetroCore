//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// TMR0 timer/counter, the shared prescaler, the T0CKI external clock input, and the
    /// watchdog timer. Counter-mode counts are driven through <see cref="Pic16C5xCpu.SetT0CKI"/>;
    /// the watchdog is observed via the OPTION-register reset value (a watchdog timeout
    /// re-runs the core register reset, restoring OPTION to 0x3F).
    /// </summary>
    [TestFixture]
    public class Pic16C5xTimerWdtTests : Pic16C5xTestFixture
    {
        // ── TMR0 counter mode via T0CKI edges (PIC1654S, default OPTION 0x3F) ─

        [Test]
        public void TMR0_CounterMode_CountsFallingEdges_OneToOne()
        {
            // Reset OPTION = 0x3F: T0CS=1 (counter), T0SE=1 (falling edge), PSA=1
            // (prescaler assigned to the WDT, so TMR0 advances 1:1 with the edge count).
            FeedFallingEdges(3);
            LoadProg((ushort)NOP);
            Step(); // the per-instruction timer update folds in the 3 counted edges

            Assert.That(cpu.Registers.TMR0, Is.EqualTo((byte)3));
        }

        // ── Prescaler divides TMR0 (CMOS so OPTION is programmable) ──────────

        [Test]
        public void TMR0_Prescaler_DividesCount()
        {
            Pic16C5xCpu c = new Pic16C5xCpu(new NullBus(), Pic16C5xVariant.Pic16C55);
            c.Reset();

            // OPTION = 0x21: T0CS=1 (counter), T0SE=0 (rising), PSA=0 (prescaler→TMR0),
            // PS=1 → prescale rate 2<<1 = 4. Eight edges → TMR0 += 8/4 = 2.
            c.Registers.W = 0x21;
            ushort[] prog = { (ushort)OPTION, (ushort)NOP };
            c.LoadProgram(prog);
            c.Registers.PC = 0;
            c.ExecuteOne(); // OPTION loads 0x21 (no edges counted yet)

            for (int i = 0; i < 8; i++)
            {
                c.SetT0CKI(1); // rising edge → counted
                c.SetT0CKI(0);
            }
            c.ExecuteOne(); // NOP — folds the 8 edges through the /4 prescaler

            Assert.That(c.Registers.TMR0, Is.EqualTo((byte)2));
        }

        // ── Watchdog timeout resets the device ───────────────────────────────

        [Test]
        public void Watchdog_Enabled_Timeout_ResetsCore()
        {
            Pic16C5xCpu c = new Pic16C5xCpu(new NullBus(), Pic16C5xVariant.Pic16C54);
            c.SetConfig(ConfigBits.WDTE); // enable the watchdog
            c.Reset();

            // OPTION = 0x08: PSA=1 (prescaler→WDT), PS=0 → postscale 1, so the watchdog
            // times out the first time its ~18,000-tick counter reaches zero.
            c.Registers.W = 0x08;
            ushort[] prog = { (ushort)OPTION, (ushort)NOP };
            c.LoadProgram(prog);
            c.Registers.PC = 0;
            c.ExecuteOne(); // OPTION = 0x08
            Assert.That(c.Registers.OPTION, Is.EqualTo((byte)0x08));

            // Run NOPs until the watchdog fires. A watchdog reset re-runs the core
            // register reset, restoring OPTION to 0x3F — the observable signal here.
            int resetAt = -1;
            for (int i = 0; i < 40000; i++)
            {
                c.ExecuteOne();
                if (c.Registers.OPTION == 0x3F) { resetAt = i; break; }
            }

            Assert.That(resetAt, Is.GreaterThan(0), "watchdog never timed out");
            // "a nominal time-out period of 18 ms (with no prescaler)" (DS30453D, 9.2.1, page 46): 18000
            // cycles of 1 us. The OPTION instruction was cycle 1 and the NOP with index i is cycle i + 2,
            // so the NOP that ends cycle 18000 has index 17998.
            Assert.That(resetAt, Is.EqualTo(17998));
        }

        [Test]
        public void Watchdog_Disabled_NoTimeout()
        {
            Pic16C5xCpu c = new Pic16C5xCpu(new NullBus(), Pic16C5xVariant.Pic16C54);
            c.Reset(); // CONFIG WDTE not set → watchdog never updates

            c.Registers.W = 0x08;
            ushort[] prog = { (ushort)OPTION, (ushort)NOP };
            c.LoadProgram(prog);
            c.Registers.PC = 0;
            c.ExecuteOne(); // OPTION = 0x08

            for (int i = 0; i < 19000; i++)
                c.ExecuteOne();

            // No watchdog reset → OPTION keeps the value we programmed.
            Assert.That(c.Registers.OPTION, Is.EqualTo((byte)0x08));
        }

        /// <summary>
        /// Drive <paramref name="count"/> falling edges on T0CKI (toggle high then low; the low transition is the counted falling edge under the default OPTION T0SE=1).
        /// </summary>
        private void FeedFallingEdges(int count)
        {
            for (int i = 0; i < count; i++)
            {
                cpu.SetT0CKI(1);
                cpu.SetT0CKI(0); // falling edge
            }
        }
    }
}
