//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

// Every [Explicit] test of this assembly (the OS, BIOS and screen runs) writes a Markdown report,
// Machines/PCAT/Reports/<test>.md in the RetroCore media folder, passed or failed.
[assembly: RetroCore.Testing.OsTestReport(typeof(RetroCore.Machines.PCAT.PcAt386Machine))]

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Runs once for the whole PC/AT test assembly: the machines run with no coin cell, so no
    /// test reads or writes the CMOS file the user's own machines keep in the PCAT Nvram folder,
    /// and every test starts from the machine's default CMOS whatever ran before it.
    /// </summary>
    /// <remarks>
    /// A test of the CMOS saving gives its machine its own folder
    /// (<see cref="MachineBase.NvramDirectoryOverride"/>), see <see cref="PcAtCmosBatteryTests"/>.
    /// </remarks>
    [SetUpFixture]
    public class PcAtTestAssemblySetup
    {
        [OneTimeSetUp]
        public void NoCoinCell()
        {
            MachineBase.NoBatteryInThisProcess = true;
        }

        [OneTimeTearDown]
        public void CoinCellBack()
        {
            MachineBase.NoBatteryInThisProcess = false;
        }
    }
}
