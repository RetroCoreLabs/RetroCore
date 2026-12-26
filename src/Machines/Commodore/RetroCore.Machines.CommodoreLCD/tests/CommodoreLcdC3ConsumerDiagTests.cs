//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using RetroCore.Machines.CommodoreLCD.Roms;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: which ROM code clears the flag TERMINAL is waiting on.
    /// </summary>
    /// <remarks>
    /// <para><b>What is already measured</b></para>
    /// TERMINAL spins at $BF0D waiting for bit 7 of <c>$C3</c> to clear or bit 0 of <c>$AD</c> to
    /// set. Interrupts are enabled and BASIC runs normally on the same hardware, so the processor
    /// is not blocked — nothing is clearing the flag.
    ///
    /// <para><b>What this asks next</b></para>
    /// Who is SUPPOSED to clear it. On a 65C02 a bit is cleared in place with <c>TRB</c>, opcode
    /// <c>$14</c> for the zero-page form, so <c>14 C3</c> in the ROM is "clear these bits of $C3".
    /// Scanning for it names the consumer, which is the routine that is never being reached.
    /// Searching the ROM beats reasoning about it: the bytes cannot be mistaken.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdC3ConsumerDiagTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is
        /// not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        /// <summary>
        /// Reports every ROM site that touches the wait flags.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — finds the ROM code that reads or clears $C3 / $040D.")]
        public void Rom_ReportsWhoTouchesTheWaitFlags()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Terminal);

            // The four ROM sockets, low to high, exactly as the MMU assembles them.
            byte[] rom = CommodoreLcdMmu.AssembleRom(
                CommodoreLcdTestRoms.SpreadsheetU105,
                CommodoreLcdTestRoms.WordProcessorU104,
                CommodoreLcdTestRoms.ApplicationsU103,
                CommodoreLcdTestRoms.KernalU102);
            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("ROM is ").Append(rom.Length).Append(" bytes").Append(Environment.NewLine);

            // TRB $C3 (clear bits) and TSB $C3 (set bits) — the two ways this flag is written.
            report.Append("TRB $C3 (clears bits of $C3):").Append(Environment.NewLine);
            ReportPattern(rom, 0x14, 0xC3, report);
            report.Append("TSB $C3 (sets bits of $C3):").Append(Environment.NewLine);
            ReportPattern(rom, 0x04, 0xC3, report);

            // Absolute reads of the mailbox byte at $040D.
            report.Append("LDA/LDX/LDY $040D:").Append(Environment.NewLine);
            ReportPattern3(rom, 0xAD, 0x0D, 0x04, report);
            ReportPattern3(rom, 0xAE, 0x0D, 0x04, report);
            ReportPattern3(rom, 0xAC, 0x0D, 0x04, report);

            // Who CALLS the serial driver. If the only callers sit on the interrupt path, the
            // driver runs when the ACIA interrupts — and this machine never wires that up.
            report.Append("JSR $BE85 / $BE91 / $BE8A (calls into the serial driver):").Append(Environment.NewLine);
            ReportPattern3(rom, 0x20, 0x85, 0xBE, report);
            ReportPattern3(rom, 0x20, 0x91, 0xBE, report);
            ReportPattern3(rom, 0x20, 0x8A, 0xBE, report);
            report.Append("JMP $BE85 / $BE91:").Append(Environment.NewLine);
            ReportPattern3(rom, 0x4C, 0x85, 0xBE, report);
            ReportPattern3(rom, 0x4C, 0x91, 0xBE, report);

            // Any other ROM code that reads the ACIA status at $F981 — the receive side.
            report.Append("LDA $F981 (ACIA status):").Append(Environment.NewLine);
            ReportPattern3(rom, 0xAD, 0x81, 0xF9, report);
            report.Append("STA/STX $F980 (ACIA transmit):").Append(Environment.NewLine);
            ReportPattern3(rom, 0x8D, 0x80, 0xF9, report);
            ReportPattern3(rom, 0x8E, 0x80, 0xF9, report);

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Appends every ROM offset holding a two-byte pattern.
        /// </summary>
        /// <param name="rom">The ROM image.</param>
        /// <param name="first">First byte of the pattern.</param>
        /// <param name="second">Second byte.</param>
        /// <param name="report">Report being built.</param>
        private static void ReportPattern(byte[] rom, byte first, byte second, StringBuilder report)
        {
            int found = 0;
            for (int i = 0; i < rom.Length - 1; i++)
            {
                if (rom[i] != first || rom[i + 1] != second) continue;
                report.Append("    rom offset $").Append(i.ToString("X5"))
                      .Append("  (bank ").Append(i / 0x4000)
                      .Append(", cpu $").Append((0x8000 + (i % 0x4000)).ToString("X4")).Append(')')
                      .Append(Environment.NewLine);
                found++;
                if (found >= 12) { report.Append("    ...").Append(Environment.NewLine); break; }
            }
            if (found == 0) report.Append("    none").Append(Environment.NewLine);
        }

        /// <summary>
        /// Appends every ROM offset holding a three-byte pattern.
        /// </summary>
        /// <param name="rom">The ROM image.</param>
        /// <param name="first">First byte of the pattern.</param>
        /// <param name="second">Second byte.</param>
        /// <param name="third">Third byte.</param>
        /// <param name="report">Report being built.</param>
        private static void ReportPattern3(byte[] rom, byte first, byte second, byte third, StringBuilder report)
        {
            int found = 0;
            for (int i = 0; i < rom.Length - 2; i++)
            {
                if (rom[i] != first || rom[i + 1] != second || rom[i + 2] != third) continue;
                report.Append("    op $").Append(first.ToString("X2"))
                      .Append(" at rom offset $").Append(i.ToString("X5"))
                      .Append("  (bank ").Append(i / 0x4000)
                      .Append(", cpu $").Append((0x8000 + (i % 0x4000)).ToString("X4")).Append(')')
                      .Append(Environment.NewLine);
                found++;
                if (found >= 12) { report.Append("    ...").Append(Environment.NewLine); break; }
            }
            if (found == 0)
            {
                report.Append("    op $").Append(first.ToString("X2")).Append(": none")
                      .Append(Environment.NewLine);
            }
        }
    }
}
