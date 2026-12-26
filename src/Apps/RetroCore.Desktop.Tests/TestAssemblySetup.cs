//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Runs once for the whole UI test assembly: the machines the tests boot run with no coin
    /// cell, so no test reads or writes the battery-backed memory files (PC/AT CMOS, Mac PRAM,
    /// BBC Master CMOS ...) the user's own machines keep in their Nvram folders, and every test
    /// starts from the machine's default contents.
    /// </summary>
    /// <remarks>
    /// <para>It also keeps every test out of the user's own settings folder (Documents\RetroCore):
    /// a settings service or main window built without a root of its own uses a temporary folder
    /// made here, and settings in the user's folder are refused, so a test that would read or
    /// write them fails loudly. On 2026-11-18 the main-window tests, run without a temporary
    /// root, made setups for the Commodore LCD, the C64 and the TDV-2215 in the user's folder and
    /// set the last machine there to the TDV-2215, so the user's program opened the terminal.
    /// Machine ROMs are still read from the user's folder (no folders are given to RetroCorePaths here), as
    /// the boot tests need them; only settings are kept out.</para>
    /// </remarks>
    [SetUpFixture]
    public class TestAssemblySetup
    {
        /// <summary>The temporary settings root of this test run.</summary>
        private string? _settingsRoot;

        [OneTimeSetUp]
        public void NoCoinCell()
        {
            MachineBase.NoBatteryInThisProcess = true;
            _settingsRoot = Path.Combine(Path.GetTempPath(), "RetroCoreUiTestSettings", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_settingsRoot);
            MachineConfigStore.RootForThisProcess = _settingsRoot;
            MachineConfigStore.RefuseUserSettingsFolder = true;
        }

        [OneTimeTearDown]
        public void CoinCellBack()
        {
            MachineBase.NoBatteryInThisProcess = false;
            MachineConfigStore.RefuseUserSettingsFolder = false;
            MachineConfigStore.RootForThisProcess = null;
            if (_settingsRoot != null && Directory.Exists(_settingsRoot))
            {
                Directory.Delete(_settingsRoot, recursive: true);
            }
            string parent = Path.Combine(Path.GetTempPath(), "RetroCoreUiTestSettings");
            if (Directory.Exists(parent) && Directory.GetFileSystemEntries(parent).Length == 0)
            {
                Directory.Delete(parent);
            }
        }
    }
}
