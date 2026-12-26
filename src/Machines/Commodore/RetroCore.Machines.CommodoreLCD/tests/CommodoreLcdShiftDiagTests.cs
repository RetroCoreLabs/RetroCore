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
    /// Diagnostic: what SHIFT actually produces, and whether the machine is stuck in upper case.
    /// </summary>
    /// <remarks>
    /// <para><b>The report this comes from</b></para>
    /// 11 September 2026: "stuck in BIG LETTER CAPS STATE on boot, shift doesn't shift".
    ///
    /// <para><b>Why this needs measuring rather than assuming</b></para>
    /// On Commodore 8-bit machines booting in upper case is CORRECT, and SHIFT+letter gives a
    /// graphics character rather than a lower-case one - the case set is toggled separately, not
    /// with SHIFT. So "everything is capitals and shift does not lower them" may be the hardware
    /// behaving exactly as it should. The way to tell is to type into BASIC and read back the
    /// screen codes, which say what the machine really received.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdShiftDiagTests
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
        /// Types unshifted and shifted keys into BASIC and reports the screen codes produced.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — reports what unshifted and shifted keys put on screen.")]
        public void TypedKeys_ReportWhatShiftProduces()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine);

            // Unshifted 'a', then shifted 'a', then unshifted '1', then shifted '1'.
            TypeKey(machine, HostKey.A, false);
            TypeKey(machine, HostKey.A, true);
            TypeKey(machine, HostKey.D1, false);
            TypeKey(machine, HostKey.D1, true);

            byte[] ram = machine.Mmu.Ram;
            int mask = ram.Length - 1;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);

            for (int row = 0; row < 16; row++)
            {
                StringBuilder codes = new StringBuilder();
                StringBuilder text = new StringBuilder();
                bool any = false;

                for (int col = 0; col < 40; col++)
                {
                    byte raw = ram[(scanBase + row * 128 + col) & mask];
                    byte code = (byte)(raw & 0x7F);
                    if (code != 0x20 && code != 0) any = true;

                    codes.Append(code.ToString("X2")).Append(' ');
                    text.Append(code == 0x20 ? ' '
                        : code >= 1 && code <= 26 ? (char)('A' + code - 1)
                        : code >= 0x30 && code < 0x7F ? (char)code : '.');
                }

                if (!any) continue;
                report.Append("row ").Append(row.ToString("00")).Append(" |")
                      .Append(text.ToString()).Append('|').Append(Environment.NewLine)
                      .Append("        ").Append(codes.ToString()).Append(Environment.NewLine);
            }

            report.Append(Environment.NewLine)
                  .Append("Screen codes 01-1A are letters. On a Commodore in UPPER CASE mode a")
                  .Append(Environment.NewLine)
                  .Append("shifted letter is a GRAPHICS code (41+), not a lower-case letter.")
                  .Append(Environment.NewLine);

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Presses a key, optionally with SHIFT held, and lets the machine settle.
        /// </summary>
        /// <param name="machine">The machine to type into.</param>
        /// <param name="key">The key to press.</param>
        /// <param name="shifted">Whether to hold SHIFT across the press.</param>
        private static void TypeKey(CommodoreLcdMachine machine, HostKey key, bool shifted)
        {
            if (shifted) machine.Keyboard.KeyDown(HostKey.LeftShift);

            machine.Keyboard.KeyDown(key);
            machine.Run(300_000);
            machine.Keyboard.KeyUp(key);
            machine.Run(300_000);

            if (shifted) machine.Keyboard.KeyUp(HostKey.LeftShift);
            machine.Run(300_000);
        }
    }
}
