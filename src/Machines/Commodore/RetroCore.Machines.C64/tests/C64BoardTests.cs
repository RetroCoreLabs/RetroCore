//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The clocks and interrupt lines of the C64 board.
    /// </summary>
    [TestFixture]
    public class C64BoardTests
    {
        private const double PalClock = 985_248;

        /// <summary>
        /// Every chip gets each clock of the processor, in a fixed order with the serial bus last, so a
        /// drive sees the lines as the CIAs left them in the same clock. The 1351 mouse sends its position
        /// every 512 clocks (1351 manual 2.3). The freeze button of a cartridge comes after the chips: it looks
        /// at the R/W pin of the access the processor is about to make.
        /// </summary>
        [Test]
        public void EveryPart_HasItsClock_InTheRightOrder()
        {
            BoardWiring wiring = new C64Machine(null, null, null).Bus.Wiring!;
            string[] names = { "VIC-II", "SID", "CIA1", "CIA2", "CPU port", "1351 mouse", "Freeze button", "IEC bus" };
            double[] rates = { PalClock, PalClock, PalClock, PalClock, PalClock, PalClock / 512, PalClock, PalClock };

            Assert.That(wiring.ClockHz, Is.EqualTo(PalClock));
            Assert.That(wiring.Clocked, Has.Count.EqualTo(names.Length));
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(wiring.Clocked[i].Name, Is.EqualTo(names[i]));
                Assert.That(wiring.Clocked[i].FrequencyHz, Is.EqualTo(rates[i]), names[i]);
            }
        }

        /// <summary>
        /// CIA 1, the VIC-II and the expansion port share IRQ; CIA 2, the RESTORE key and the expansion port share
        /// NMI (Commodore 64 Programmer's Reference Guide, "The Expansion Port": pin 4 is IRQ, pin D is NMI).
        /// The freeze button of a cartridge pulls both.
        /// </summary>
        [Test]
        public void InterruptLines_HaveTheRightParts()
        {
            BoardWiring wiring = new C64Machine(null, null, null).Bus.Wiring!;

            Assert.That(wiring.Irq, Has.Count.EqualTo(4));
            Assert.That(wiring.Irq[0], Is.SameAs(wiring.Clocked[2].Device), "CIA 1");
            Assert.That(wiring.Irq[1], Is.SameAs(wiring.Clocked[0].Device), "VIC-II");
            Assert.That(wiring.Nmi, Has.Count.EqualTo(3));
            Assert.That(wiring.Nmi[0], Is.SameAs(wiring.Clocked[3].Device), "CIA 2");
            Assert.That(wiring.Nmi[1], Is.InstanceOf<CommodoreRestoreKey>());
        }

        // The chips have to see each access in its own clock, so the board asks for it and does not leave it to the CPU.
        [Test]
        public void TheProcessor_IsAskedForAccurateTiming_AndHasItsClock()
        {
            CpuMOS6502 cpu = new C64Machine(null, null, null).Cpu;

            Assert.That(cpu.Options.Timing, Is.EqualTo(CpuTiming.Accurate));
            Assert.That(cpu.PrepareToRun, Throws.Nothing);
        }
    }
}
