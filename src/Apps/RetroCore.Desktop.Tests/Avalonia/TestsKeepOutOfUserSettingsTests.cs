//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using Avalonia.Headless.NUnit;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Abstractions.Paths;
using RetroCore.Desktop.Hosting.Config;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// No test reads or writes the user's own settings folder (Documents\RetroCore): a settings
    /// service or main window built with no root of its own uses the test run's temporary folder,
    /// and settings in the user's folder are refused (TestSettingsFolder).
    /// </summary>
    /// <remarks>
    /// On 2026-11-18 the main-window tests, run without a temporary root, made setups for three
    /// machines in the user's folder and changed the machine the user's program opens.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class TestsKeepOutOfUserSettingsTests
    {
        /// <summary>
        /// A settings service built with no root, and no folders given to RetroCorePaths, uses the
        /// test run's temporary folder.
        /// </summary>
        [Test]
        public void ASettingsServiceWithNoRoot_UsesTheTestRunsFolder()
        {
            // No earlier test may leave its folders in place (TempRetroCoreRoot and the storage tests
            // put them back); a leak would fail here first.
            Assert.That(RetroCorePaths.HasGivenFolders, Is.False, "no test left its folders in RetroCorePaths");
            RetroCoreConfigService config = new RetroCoreConfigService();
            Assert.That(MachineConfigStore.RootForThisProcess, Is.Not.Null, "the test run has a settings folder of its own");
            Assert.That(config.Machines.Root, Is.EqualTo(MachineConfigStore.RootForThisProcess));
            Assert.That(Same(config.Machines.Root, RetroCorePaths.GetPlatformRoot()), Is.False, "never the user's folder");
        }

        /// <summary>
        /// Settings in the user's own folder are refused in a test run, loudly.
        /// </summary>
        [Test]
        public void SettingsInTheUsersFolder_AreRefused()
        {
            string user = RetroCorePaths.GetPlatformRoot();
            Assert.Throws<InvalidOperationException>(() => new RetroCoreConfigService(user));
            Assert.Throws<InvalidOperationException>(() => new MachineConfigStore(user));
            Assert.Throws<InvalidOperationException>(() => MachineConfigMigration.Run(user, new System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>>()));
        }

        /// <summary>
        /// The program's main window, built with no temporary root of its own, keeps its settings
        /// in the test run's folder.
        /// </summary>
        [AvaloniaTest]
        public void TheMainWindow_KeepsItsSettingsInTheTestRunsFolder()
        {
            Assert.That(RetroCorePaths.HasGivenFolders, Is.False, "no test left its folders in RetroCorePaths");
            MainWindow? window = null;
            try
            {
                window = new MainWindow();
                Assert.That(window.ConfigForTests.Machines.Root, Is.EqualTo(MachineConfigStore.RootForThisProcess));
                Assert.That(Same(window.ConfigForTests.Machines.Root, RetroCorePaths.GetPlatformRoot()), Is.False);
            }
            finally
            {
                window?.Close();
            }
        }

        /// <summary>
        /// The debugger window, opened with no folder named, writes its settings in the test run's
        /// folder when it closes.
        /// </summary>
        [AvaloniaTest]
        public void TheDebuggerWindow_KeepsItsSettingsInTheTestRunsFolder()
        {
            string file = Path.Combine(MachineConfigStore.RootForThisProcess!, "Debugger", "prefs.json");
            File.Delete(file);
            RetroCore.Desktop.Debugger.Views.DebuggerWindow window = new RetroCore.Desktop.Debugger.Views.DebuggerWindow();
            window.Show();
            window.Close();
            Assert.That(File.Exists(file), Is.True, "written when the window closed: " + file);
        }

        /// <summary>Whether two folder paths name the same folder.</summary>
        private static bool Same(string a, string b)
        {
            return string.Equals(
                Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
