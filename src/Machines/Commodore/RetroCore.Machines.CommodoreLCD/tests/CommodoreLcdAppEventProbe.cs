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
    /// Diagnostic: traces the application-dispatch event codes (X at $8420, the
    /// L8420_JSR_L8277_JMP_LFA67 wrapper) an app receives after BootToApp — to see whether the target
    /// app gets its init event (X=$04/$06, prints banner + sets up its input loop) or only the run
    /// event (X=$08).
    /// </summary>
    [TestFixture]
    public class CommodoreLcdAppEventProbe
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
        [Explicit("Diagnostic — app dispatch event codes after BootToApp.")]
        public void Probe_AppEvents()
        {
            // Normal first boot (force-format → establish → monitor). Trace every app-dispatch event.
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < 12_000_000; i++)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                if (pc == 0x8420)
                    sb.Append($"X=${(byte)machine.Cpu65C02.Registers.X:X2}@$0200=${machine.Mmu.Ram[0x0200]:X2},$0203=${machine.Mmu.Ram[0x0203]:X2} ");
                machine.Run(1);
            }
            if (sb.Length == 0) sb.Append("(no app-dispatch $8420 hits during a normal boot)");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
