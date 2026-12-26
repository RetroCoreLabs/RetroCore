//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: catches the cold-init MODKEY check at L8582 ($85B3 lda MODKEY) and reports the
    /// modifier byte the KERNAL sees — to confirm whether the force-format combo (CBM+SHIFT+STOP) is
    /// held at that moment, which routes to L87C5 (format the V1541 RAM disk → menu/BASIC).
    /// </summary>
    [TestFixture]
    public class CommodoreLcdFormatProbe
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

        [Test]
        [Explicit("Diagnostic — reports MODKEY at the L8582 format check.")]
        public void Probe_ModkeyAtFormatCheck()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int steps = 0;
            bool reachedFormat = false;
            bool reachedPressKey = false;
            // Run until we see the format ($87C5) or the "PRESS ANY KEY" blocking read ($B6DF), to learn
            // which branch L8582 actually takes.
            while (steps++ < 12_000_000 && !reachedFormat && !reachedPressKey)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                if (pc == 0x87C5) { reachedFormat = true; sb.Append($"  reached FORMAT L87C5 at step {steps}\n"); }
                else if (pc == 0xB6DF) { reachedPressKey = true; sb.Append($"  reached PRESS-ANY-KEY (GET_KEY_BLOCKING) at step {steps}\n"); }
                machine.Run(1);
            }
            if (!reachedFormat && !reachedPressKey) sb.Append("  (reached neither branch)\n");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
