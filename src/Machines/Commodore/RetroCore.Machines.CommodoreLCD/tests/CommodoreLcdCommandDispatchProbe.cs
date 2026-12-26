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
    /// Diagnostic: detects whether the COMMAND app ($804C) is dispatched after boot, whether it takes
    /// the X=$08 "run" path ($8052, the V1541 OPEN of "command.cmd"), and where it ends up.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdCommandDispatchProbe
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
        [Explicit("Diagnostic — COMMAND app dispatch + V1541 open.")]
        public void Probe_CommandDispatch()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            int commandEntry = 0, commandRun = 0, monStart = 0;
            int steps = 0;
            int firstCommandStep = 0, firstMonStep = 0;
            while (steps++ < 12_000_000)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                if (pc == 0x804C) { if (commandEntry == 0) firstCommandStep = steps; commandEntry++; }
                else if (pc == 0x8052) commandRun++;
                else if (pc == 0xC700 || pc == 0xC76E) { if (monStart == 0) firstMonStep = steps; monStart++; }
                machine.Run(1);
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nCOMMAND entry($804C) hits={commandEntry} (firstStep={firstCommandStep})\n");
            sb.Append($"COMMAND run/X=08 path($8052) hits={commandRun}\n");
            sb.Append($"MONITOR input region hits={monStart} (firstStep={firstMonStep})\n");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
