//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// This file is compiled into every test project that can use the machine settings (see
// eng/build/TestDataFolderGuard.targets), so there is one copy of the code and a new test project
// gets it without doing anything.

#nullable enable

using System;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Media.Catalogue;

namespace RetroCore.Testing
{
    /// <summary>
    /// Gives the machine settings (setups, config.json) and the media catalogue's cache of a test
    /// run a temporary folder, and refuses settings in the user's own data folder.
    /// </summary>
    /// <remarks>
    /// On 2026-11-18 the main-window tests, run without a temporary folder, made setups for the
    /// Commodore LCD, the C64 and the TDV-2215 in the user's folder and set the last machine there
    /// to the TDV-2215, so the user's program opened the terminal. On 2026-12-28 the test that gives
    /// every command without a parameter was seen to delete nine site indexes in the user's cache
    /// (<c>media.refresh</c>) and to write the state of a ratings download there. ROMs and disks are still read
    /// from the user's folder (no folders are given to RetroCorePaths here).
    /// </remarks>
    internal static class TestSettingsFolder
    {
        /// <summary>The run's folder. It is made on disk by the first test that saves settings.</summary>
        private static readonly string s_folder = Path.Combine(Path.GetTempPath(), "RetroCoreTestSettings-" + Guid.NewGuid().ToString("N"));

        // ── Public methods ──

        /// <summary>
        /// Makes a new empty settings folder inside the run's folder and uses it for settings that
        /// name no folder, until <see cref="PutBack"/>.
        /// </summary>
        /// <param name="name">
        /// The folder's name, for example the name of the fixture.
        /// </param>
        /// <returns>
        /// The full path of the folder.
        /// </returns>
        public static string UseNew(string name)
        {
            string folder = Path.Combine(s_folder, name + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            MachineConfigStore.RootForThisProcess = folder;
            return folder;
        }

        /// <summary>
        /// Uses the run's own folder again and deletes the folder <see cref="UseNew"/> made.
        /// </summary>
        public static void PutBack()
        {
            string? inUse = MachineConfigStore.RootForThisProcess;
            if (inUse != null && inUse.StartsWith(s_folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                Delete(inUse);
            }
            MachineConfigStore.RootForThisProcess = s_folder;
            MachineConfigStore.RefuseUserSettingsFolder = true;
        }

        // ── Private methods ──

        /// <summary>
        /// Sets the folder when the test program is loaded, before any set-up runs.
        /// </summary>
#pragma warning disable CA2255 // This is a test program, not a library others load.
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Start()
        {
            PutBack();
            MediaCatalogueRegistry.CacheDirectoryForThisProcess = Path.Combine(s_folder, "MediaCatalogue");
            AppDomain.CurrentDomain.ProcessExit += DeleteTheFolder;
        }

        private static void DeleteTheFolder(object? sender, EventArgs e)
        {
            Delete(s_folder);
        }

        private static void Delete(string folder)
        {
            if (!Directory.Exists(folder)) return;

            // A copied disk image keeps the read-only mark of its source, which stops the delete.
            string[] files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                File.SetAttributes(files[i], FileAttributes.Normal);
            }
            Directory.Delete(folder, recursive: true);
        }
    }
}
