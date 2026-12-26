//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

// Every [Explicit] test of this assembly (BIOS start-ups, OS boots) writes a Markdown report,
// Machines/PCXT/Reports/<test>.md in the RetroCore media folder, passed or failed.
[assembly: RetroCore.Testing.OsTestReport(typeof(RetroCore.Machines.PCXT.PcXtMachine))]

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Runs once for the whole PC/XT test assembly (machine pcxt): the
    /// machines run with no battery, so no test reads or writes the battery-backed memory the
    /// user's own XT keeps in its Nvram folder (the station address table of the NE1000 and
    /// NE2000 cards, since 2026-11-19), and every test starts from the machine's defaults.
    /// </summary>
    /// <remarks>
    /// The same as the PC/AT test assembly's set-up. A test of the saving itself would give its
    /// machine its own folder (<see cref="MachineBase.NvramDirectoryOverride"/>).
    /// </remarks>
    [SetUpFixture]
    public class XtTestAssemblySetup
    {
        [OneTimeSetUp]
        public void NoBattery()
        {
            MachineBase.NoBatteryInThisProcess = true;
        }

        [OneTimeTearDown]
        public void BatteryBack()
        {
            MachineBase.NoBatteryInThisProcess = false;
        }
    }
}
