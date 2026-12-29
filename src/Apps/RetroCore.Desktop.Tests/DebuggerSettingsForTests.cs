//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Desktop.Debugger.Services;
using RetroCore.Hosting.Machines.Config;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Gives the debugger a settings folder inside the test run's temporary settings folder, which is
    /// deleted when the run ends (TestSettingsFolder).
    /// </summary>
    /// <remarks>
    /// Several tests open a debugger window: the S/370 toolbar test presses its button and the window
    /// smoke test opens every window. Each one wrote <c>prefs.json</c> in the user's folder when it closed.
    /// </remarks>
    [SetUpFixture]
    public sealed class DebuggerSettingsForTests
    {
        /// <summary>
        /// Sets the folder, before the first test runs.
        /// </summary>
        [OneTimeSetUp]
        public void UseTheTestRunsFolder()
        {
            string? root = MachineConfigStore.RootForThisProcess;
            Assert.That(root, Is.Not.Null, "the test run has a settings folder of its own");
            string folder = Path.Combine(root!, "Debugger");
            Directory.CreateDirectory(folder);
            DebuggerPrefs.DirectoryForThisProcess = folder;
        }
    }
}
