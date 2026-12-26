//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Runs once for the whole Sun4m test assembly: the machines run with no battery, so no test
    /// reads or writes the NVRAM files the user's own SS10 / SS20 keep in the Sun4m Nvram folder,
    /// and every test starts from an empty configuration area whatever ran before it.
    /// </summary>
    /// <remarks>
    /// A test of the saving gives its machine its own folder
    /// (<see cref="MachineBase.NvramDirectoryOverride"/>), see <see cref="Sun4mSuperSparcNvramBatteryTests"/>.
    /// </remarks>
    [SetUpFixture]
    public class Sun4mTestAssemblySetup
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
