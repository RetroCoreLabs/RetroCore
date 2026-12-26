//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: what TERMINAL programmed into the ACIA before it stopped.
    /// </summary>
    /// <remarks>
    /// <para><b>The chain established so far</b></para>
    ///  - TERMINAL spins at $BF0D waiting for bit 7 of <c>$C3</c> to clear.
    ///  - The only code in the whole 128 KB ROM that clears it is at $BE9D, immediately after
    ///    <c>STX $F980</c> at $BE9A — the one and only write to the ACIA transmit register.
    ///  - Nothing in the ROM calls or jumps to that routine, and it is entered by falling in from
    ///    <c>LDA $F981</c> at $BE7B, a read of the ACIA status. That is the shape of an interrupt
    ///    service routine reached through a vector.
    ///  - This machine ORs only the two VIAs onto the processor's interrupt line. The ACIA has no
    ///    interrupt output at all, so that routine can never be entered.
    ///
    /// <para><b>What remains to confirm</b></para>
    /// Whether TERMINAL actually asked the ACIA for interrupts. The command register's transmit
    /// and receive interrupt-control bits say so directly, and they decide whether wiring the
    /// interrupt up would fire at the right moments or simply storm.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdTerminalAciaDiagTests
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
        /// Reports the ACIA's programmed command and control registers in TERMINAL.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — reports the ACIA command/control registers as TERMINAL left them.")]
        public void Terminal_ReportsHowItProgrammedTheAcia()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));

            // Count every change of the interrupt output, from before the application starts, so a
            // pin that asserts once and is then consumed can be told from one that never asserts.
            int assertCount = 0;
            int releaseCount = 0;
            machine.Acia.OnInterruptChanged += asserted =>
            {
                if (asserted) assertCount++;
                else releaseCount++;
            };

            machine.BootToApp(CommodoreLcdApp.Terminal);
            int assertsAfterBoot = assertCount;
            machine.Run(2_000_000);

            // PeekByte, not ReadByte: reading the status register has side effects on this chip and
            // a diagnostic must not change what it is measuring.
            byte status = machine.Acia.PeekByte(0xF981);
            byte command = machine.Acia.PeekByte(0xF982);
            byte control = machine.Acia.PeekByte(0xF983);

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("interrupt asserts during boot = ").Append(assertsAfterBoot)
                  .Append(", total asserts = ").Append(assertCount)
                  .Append(", releases = ").Append(releaseCount)
                  .Append(Environment.NewLine)
                  .Append("ACIA status  $F981 = $").Append(status.ToString("X2")).Append(Environment.NewLine)
                  .Append("ACIA command $F982 = $").Append(command.ToString("X2")).Append(Environment.NewLine)
                  .Append("ACIA control $F983 = $").Append(control.ToString("X2")).Append(Environment.NewLine)
                  .Append(Environment.NewLine)
                  .Append("command bit 0 DTR        = ").Append((command & 0x01) != 0 ? "1" : "0").Append(Environment.NewLine)
                  .Append("command bit 1 RX IRQ off = ").Append((command & 0x02) != 0 ? "1 (receive interrupt DISABLED)" : "0 (receive interrupt ENABLED)").Append(Environment.NewLine)
                  .Append("command bits 3-2 TX ctrl = ").Append(((command >> 2) & 0x03).ToString())
                  .Append(((command >> 2) & 0x03) == 1 ? " (transmit interrupt ENABLED)" : " (transmit interrupt off)")
                  .Append(Environment.NewLine);

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }
    }
}
