//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// Keeps every machine in this test assembly away from the user's saved set-up memory.
    /// </summary>
    /// <remarks>
    /// A machine loads its saved set-up memory in its constructor, before a test can point it at a
    /// scratch folder, so without this a test boot starts from the user's own TDV 2200 settings.
    /// A test of the saving sets the machine's folder and calls LoadNonVolatileMemory itself.
    /// </remarks>
    [SetUpFixture]
    public sealed class NoBatteryForTheseTests
    {
        /// <summary>
        /// Runs once before any test in the assembly.
        /// </summary>
        [OneTimeSetUp]
        public void KeepOutOfTheUserSettings()
        {
            MachineBase.NoBatteryInThisProcess = true;
        }
    }
}
