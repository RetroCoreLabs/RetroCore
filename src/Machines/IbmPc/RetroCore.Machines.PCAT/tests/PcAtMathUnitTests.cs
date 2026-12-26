//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Intelx86.MathUnit;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The fpu setting of the 486 boards: the 486 DX's math unit, the CMOS equipment bit, and the
    /// AT numeric error circuit (FERR# to IRQ 13, port F0h; i486 DX data sheet section 7.2.15).
    /// </summary>
    [TestFixture]
    public class PcAtMathUnitTests
    {
        [Test]
        public void Fpu_option_fits_the_unit_and_sets_the_cmos_coprocessor_bit()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            Assert.That(machine.MathUnitFitted, Is.False, "the 486 SX by default");

            machine.ConfigureFromArgs(new[] { "--fpu=true" });
            Assert.That(machine.MathUnitFitted, Is.True);
            Assert.That(machine.MathErrorLatch, Is.Not.Null);
            Assert.That(machine.Rtc.ReadRegisterDirect(0x14) & 0x02, Is.EqualTo(0x02), "CMOS 14h bit 1: coprocessor present");

            machine.ConfigureFromArgs(new[] { "--fpu=false" });
            Assert.That(machine.MathUnitFitted, Is.False);
            Assert.That(machine.MathErrorLatch, Is.Null);
            Assert.That(machine.Rtc.ReadRegisterDirect(0x14) & 0x02, Is.Zero);
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--fpu=maybe" }));
        }

        [Test]
        public void The_plain_486_model_has_the_later_486_dx_with_its_math_unit_wired_from_the_start()
        {
            // Its processor is the later 486 DX (CPUID says "bit 0 = FPU"), so the unit, the AT
            // numeric error circuit and the CMOS bit are there without the fpu setting, and the
            // setting cannot take them out.
            PcAt486Machine machine = new PcAt486Machine();
            Assert.That(machine.Cpu80x86.Level, Is.EqualTo(RetroCore.CPU.Intelx86.CpuLevel.Intel80486DX));
            Assert.That(machine.MathUnitFitted, Is.True);
            Assert.That(machine.MathErrorLatch, Is.Not.Null);
            Assert.That(machine.Rtc.ReadRegisterDirect(0x14) & 0x02, Is.EqualTo(0x02), "CMOS 14h bit 1: coprocessor present");

            machine.ConfigureFromArgs(new[] { "--fpu=true" });
            Assert.That(machine.MathUnitFitted, Is.True);
            Assert.That(machine.MathErrorLatch, Is.Not.Null);

            ArgumentException refused = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--fpu=false" }))!;
            Assert.That(refused.Message, Does.Contain("always has its math unit"));
            Assert.That(machine.MathUnitFitted, Is.True, "still fitted after the refused setting");
        }

        [Test]
        public void The_cs4031_board_keeps_the_early_486()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            Assert.That(machine.Cpu80x86.Level, Is.EqualTo(RetroCore.CPU.Intelx86.CpuLevel.Intel80486));
        }

        [Test]
        public void Fpu_option_is_refused_on_a_386_board()
        {
            PcAt386Machine machine = new PcAt386Machine();
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--fpu=true" }));
        }

        [Test]
        public void Ferr_raises_irq13_and_out_f0_clears_it_and_drives_ignne()
        {
            X87MathUnit unit = new X87MathUnit();
            unit.Reset();
            bool irq = false;
            int edges = 0;
            PcAtMathErrorLatch latch = new PcAtMathErrorLatch(unit, level =>
            {
                irq = level;
                edges++;
            });

            // An unmasked error pending (IE unmasked and set, so ES) drives FERR#.
            unit.ControlWord = 0x037E;
            unit.LoadStatusWord(0x0001);
            Assert.That(unit.MathErrorLine, Is.True, "FERR# active");
            Assert.That(irq, Is.True, "IRQ 13 raised");
            Assert.That(unit.IgnoreNumericError, Is.False, "IGNNE# not yet driven");

            latch.WritePort(0xF0, 0x00);
            Assert.That(irq, Is.False, "OUT F0h clears the IRQ 13 latch");
            Assert.That(unit.IgnoreNumericError, Is.True, "OUT F0h drives IGNNE# while FERR# is active");

            unit.ClearExceptions();   // FNCLEX
            Assert.That(unit.MathErrorLine, Is.False);
            Assert.That(unit.IgnoreNumericError, Is.False, "IGNNE# released when FERR# goes inactive");
            Assert.That(edges, Is.EqualTo(2));
            Assert.That(latch.ReadPort(0xF0), Is.EqualTo((byte)0xFF), "nothing drives a read of F0h");
        }

        /// <summary>
        /// With the math unit fitted the AMI BIOS finds it: its configuration box after the
        /// setup restart names the math processor.
        /// </summary>
        [Test]
        [Explicit("BIOS POST through setup, runs for minutes")]
        public void AmiBios_reports_the_math_unit()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            machine.ConfigureFromArgs(new[] { "--fpu=true" });
            string screen = AmiCs4031Setup.SetDrivesAndRestart(machine, "1.44", 0, "Numeric Processor", 60);
            TestContext.Progress.WriteLine(screen);
            // Seen 2026-11-18: "Main Processor     : 486DX or 487SX" and "Numeric Processor  : Present".
            Assert.That(AmiCs4031Setup.LineWith(screen, "Numeric Processor"), Does.Contain(": Present"), "the BIOS must find the math unit. Screen:\n" + screen);
            Assert.That(AmiCs4031Setup.LineWith(screen, "Main Processor"), Does.Contain("486DX"), "the processor is named a 486 DX. Screen:\n" + screen);
        }
    }
}
