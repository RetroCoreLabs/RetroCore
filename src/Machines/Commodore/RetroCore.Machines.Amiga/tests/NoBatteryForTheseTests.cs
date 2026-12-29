//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Keeps every machine in this test assembly away from the user's battery clock file.
    /// </summary>
    /// <remarks>
    /// A machine loads its battery file in its constructor, before a test can point it at a folder of
    /// its own. A test of the saving sets that folder and calls LoadNonVolatileMemory itself.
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
