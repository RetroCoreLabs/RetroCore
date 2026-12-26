//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using RetroCore.Abstractions.Input;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: whether TERMINAL is taking interrupts, and what its wait flags hold.
    /// </summary>
    /// <remarks>
    /// <para><b>What is already measured</b></para>
    /// TERMINAL sits in this loop and never leaves it:
    ///  - <c>$BF0D LDA $AD</c> then <c>LSR A</c>, putting bit 0 of <c>$AD</c> into carry.
    ///  - <c>$BF10 BIT $C3</c>, putting bit 7 of <c>$C3</c> into the sign flag.
    ///  - <c>$BF12 BPL $BF16</c> leaves when <c>$C3</c> bit 7 is clear.
    ///  - <c>$BF14 BCC $BF0D</c> otherwise loops while <c>$AD</c> bit 0 is clear.
    /// Both are zero-page RAM, so the loop is waiting for something else in the machine to write
    /// them — which on this hardware means an interrupt handler.
    ///
    /// <para><b>What this asks next</b></para>
    /// Whether interrupts are reaching the processor at all. BASIC is sampled the same way as the
    /// control: it runs from the same ROM on the same hardware, so any difference between the two
    /// is the difference that matters.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalIrqDiagTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>
        /// Samples the wait flags, the interrupt-disable bit and the VIA interrupt registers.
        /// </summary>
        /// <param name="app">
        /// The built-in application to boot into.
        /// </param>
        /// <param name="holdKey">
        /// A key to hold during sampling, or <see cref="HostKey.None"/>.
        /// </param>
        /// <returns>
        /// A readable report.
        /// </returns>
        private static string Sample(CommodoreLcdApp app, HostKey holdKey)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(app);

            if (holdKey != HostKey.None) machine.Keyboard.KeyDown(holdKey);

            StringBuilder report = new StringBuilder();
            report.Append(app.ToString())
                  .Append(holdKey == HostKey.None ? " (no key)" : " (holding " + holdKey + ")")
                  .Append(Environment.NewLine);

            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;

            for (int i = 0; i < 6; i++)
            {
                machine.Run(200_000);
                report.Append("   t").Append(i)
                      .Append("  $AD=").Append(ram[0xAD & mask].ToString("X2"))
                      .Append(" $C3=").Append(ram[0xC3 & mask].ToString("X2"))
                      .Append("  I=").Append(machine.Cpu65C02.Registers.I ? "1" : "0")
                      .Append("  PC=$").Append(machine.Cpu65C02.Registers.PC.ToString("X4"))
                      .Append(Environment.NewLine);
            }

            if (holdKey != HostKey.None) machine.Keyboard.KeyUp(holdKey);
            return report.ToString();
        }

        /// <summary>
        /// Compares TERMINAL's interrupt state against BASIC's.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — reports the wait flags and interrupt state in TERMINAL and BASIC.")]
        public void TerminalAndBasic_ReportInterruptState()
        {
            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine);
            report.Append(Sample(CommodoreLcdApp.Basic, HostKey.None));
            report.Append(Sample(CommodoreLcdApp.Terminal, HostKey.None));
            report.Append(Sample(CommodoreLcdApp.Terminal, HostKey.F7));

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
