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
    /// Diagnostic: which key switches the Commodore LCD between upper and lower case.
    /// </summary>
    /// <remarks>
    /// <para><b>The question</b></para>
    /// 11 September 2026: "I have seen lower case, how do I switch to it?" The machine boots in
    /// upper case, which is correct for a Commodore, and SHIFT gives graphics rather than lower
    /// case - so something else does it.
    ///
    /// <para><b>What to watch</b></para>
    /// Bit 0 of the LCD mode register selects the second font bank, which is the lower-case set.
    /// So the answer is simply whichever key press flips that bit, and this tries the candidates
    /// the key matrix offers: the Commodore key (mapped to Left Alt), CAPS (mapped to Caps Lock),
    /// and the Commodore key held with SHIFT, which is how it works on a C64.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdCaseToggleDiagTests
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
        /// Tries each candidate and reports which one flips the font bank.
        /// </summary>
        [Test]
        [Explicit("Diagnostic — finds the key that switches the LCD to lower case.")]
        public void CaseToggle_ReportsWhichKeyDoesIt()
        {
            StringBuilder report = new StringBuilder();
            report.Append(Environment.NewLine)
                  .Append("Bit 0 of the LCD mode register selects the lower-case font bank.")
                  .Append(Environment.NewLine).Append(Environment.NewLine);

            TryCombo(report, "C= (Left Alt) alone", HostKey.LeftAlt, HostKey.None);
            TryCombo(report, "CAPS (Caps Lock) alone", HostKey.CapsLock, HostKey.None);
            TryCombo(report, "C= + SHIFT", HostKey.LeftAlt, HostKey.LeftShift);
            TryCombo(report, "CAPS + SHIFT", HostKey.CapsLock, HostKey.LeftShift);

            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass(report.ToString());
        }

        /// <summary>
        /// Presses one key, optionally with a modifier, and reports the mode register either side.
        /// </summary>
        /// <param name="report">Report being built.</param>
        /// <param name="label">How to name this combination.</param>
        /// <param name="key">The key to press.</param>
        /// <param name="modifier">A modifier to hold, or <see cref="HostKey.None"/>.</param>
        private static void TryCombo(StringBuilder report, string label, HostKey key, HostKey modifier)
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
            machine.BootToApp(CommodoreLcdApp.Basic);

            byte before = machine.Lcd.ModeRegister;

            if (modifier != HostKey.None) machine.Keyboard.KeyDown(modifier);
            machine.Keyboard.KeyDown(key);
            machine.Run(200_000);
            machine.Keyboard.KeyUp(key);
            if (modifier != HostKey.None) machine.Keyboard.KeyUp(modifier);
            machine.Run(1_000_000);

            byte after = machine.Lcd.ModeRegister;

            report.Append("  ").Append(label.PadRight(24))
                  .Append(" mode $").Append(before.ToString("X2"))
                  .Append(" -> $").Append(after.ToString("X2"))
                  .Append((before & 1) != (after & 1) ? "   FONT BANK CHANGED" : "   no change")
                  .Append(Environment.NewLine);

            TestContext.Progress.WriteLine(label + ": " + before.ToString("X2") + " -> " + after.ToString("X2"));
        }
    }
}
