//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text.Json;

using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Printing;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// For tests: starts a machine with a setup by name, from COPIES of the setup, its BIOS
    /// settings and its disk images in a temporary settings root, so a test never changes the
    /// user's setups, BIOS settings or disks.
    /// </summary>
    /// <remarks>
    /// <para>Design: section 9 of <c>src/docs/architecture/machine-setups-design.md</c>.
    /// The setups can come from the repository (a folder holding one folder per setup, for the OS
    /// documents and tests) or from a machine home's <c>Setups/&lt;board&gt;</c> folder.</para>
    /// <para>A missing setup, or a setup that names an image that is not there, is an error that
    /// names the setup or the file and its folder: a test that cannot run its setup fails, it is
    /// never skipped. An image named by a full path outside the Media folder is refused too, since
    /// a test setup must work on any computer.</para>
    /// <para>Use: <c>MachineStartSettings start = MachineSetupTestCopy.Make(board, setupsFolder,
    /// "PC-DOS 3.30", mediaFolder, tempRoot);</c> then point
    /// <see cref="RetroCore.Machines.Base.MachineBase.NvramDirectoryForProgram"/> at
    /// <see cref="MachineStartSettings.NvramFolderFor"/>, build the machine and call
    /// <see cref="MachineStartSettings.ApplyToAttached"/> - or register the result with a host, so
    /// <c>machine.start</c> does it. The caller deletes the temporary root afterwards.</para>
    /// </remarks>
    public static class MachineSetupTestCopy
    {
        /// <summary>
        /// Copies one setup and everything it names into a temporary settings root and puts it in use.
        /// </summary>
        /// <param name="board">The board (machine folder and board id).</param>
        /// <param name="sourceSetupsFolder">The folder holding one folder per setup of the board.</param>
        /// <param name="setupName">The setup's name, as written in its <c>setup.json</c>, or its folder name.</param>
        /// <param name="sourceMediaFolder">The Media folder the setup's image paths are relative to.</param>
        /// <param name="tempRoot">The temporary settings root to copy into (made when missing).</param>
        /// <returns>The start settings over the temporary root, with the setup in use.</returns>
        /// <exception cref="FileNotFoundException">The setup, or an image it names, is not there.</exception>
        /// <exception cref="InvalidOperationException">The setup cannot be put in use, or names an image outside the Media folder.</exception>
        public static MachineStartSettings Make(MachineConfigKey board, string sourceSetupsFolder, string setupName, string sourceMediaFolder, string tempRoot)
        {
            if (!board.IsValid) throw new ArgumentException("A board is required.", nameof(board));
            if (string.IsNullOrWhiteSpace(setupName)) throw new ArgumentException("A setup name is required.", nameof(setupName));
            string? sourceDir = FindSetup(sourceSetupsFolder, setupName);
            if (sourceDir == null)
            {
                throw new FileNotFoundException("The board " + board.MachineId + " has no setup called '" + setupName.Trim()
                    + "' in " + sourceSetupsFolder + ".");
            }

            Directory.CreateDirectory(tempRoot);
            MachineConfigStore store = new MachineConfigStore(tempRoot);
            store.Setups.EnsureSetups(board);
            CopyFolder(sourceDir, Path.Combine(store.Setups.ModelFolder(board), Path.GetFileName(sourceDir)));
            string name = NameIn(sourceDir) ?? Path.GetFileName(sourceDir);
            if (!store.LoadSetup(board, name, out string? problem))
            {
                throw new InvalidOperationException(problem ?? "The setup '" + name + "' of " + board.MachineId + " could not be put in use.");
            }

            // Every image the setup names is copied into the temporary Media folder at the same place.
            string media = Path.Combine(store.Setups.MachineHome(board), RetroCorePaths.MediaSubfolder);
            MachineConfig config = store.GetMachine(board);
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks != null)
            {
                for (int i = 0; i < disks.Length; i++)
                {
                    CopyImage(board, name, media, sourceMediaFolder, disks[i].Path);
                }
            }
            if (!string.IsNullOrEmpty(config.Cartridge))
            {
                CopyImage(board, name, media, sourceMediaFolder, config.Cartridge!);
            }

            return new MachineStartSettings(new PrinterSettingsKeeper(), new ControllerSettingsKeeper())
            {
                Store = store,
            };
        }

        /// <summary>
        /// Finds a setup's folder by the name in its <c>setup.json</c> or by its folder name.
        /// </summary>
        private static string? FindSetup(string sourceSetupsFolder, string setupName)
        {
            if (!Directory.Exists(sourceSetupsFolder)) return null;
            string wanted = setupName.Trim();
            string? byFolder = MachineSetupStore.FolderNameFor(wanted, out string? _);
            string[] dirs = Directory.GetDirectories(sourceSetupsFolder);
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!File.Exists(Path.Combine(dirs[i], MachineSetupStore.SetupFileName))) continue;
                if (string.Equals(NameIn(dirs[i]), wanted, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileName(dirs[i]), byFolder, StringComparison.OrdinalIgnoreCase))
                {
                    return dirs[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Reads the name written in a setup folder's <c>setup.json</c>, or null.
        /// </summary>
        private static string? NameIn(string setupDir)
        {
            try
            {
                MachineConfig? config = JsonSerializer.Deserialize<MachineConfig>(
                    File.ReadAllText(Path.Combine(setupDir, MachineSetupStore.SetupFileName)), MachineConfigStore.JsonOptions);
                return config?.Name;
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Copies one image (or folder-as-disk) the setup names from the source Media folder to the
        /// same place in the temporary one.
        /// </summary>
        private static void CopyImage(MachineConfigKey board, string setupName, string media, string sourceMediaFolder, string target)
        {
            string relative = Path.GetRelativePath(media, target);
            if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The setup '" + setupName + "' of " + board.MachineId + " names the image "
                    + target + ", outside the Media folder; a setup used by tests names its images inside Media.");
            }
            string source = Path.Combine(sourceMediaFolder, relative);
            if (Directory.Exists(source))
            {
                CopyFolder(source, target);
                return;
            }
            if (!File.Exists(source))
            {
                throw new FileNotFoundException("The setup '" + setupName + "' of " + board.MachineId + " names the image "
                    + Path.GetFileName(source) + ", which was not found in " + Path.GetDirectoryName(source) + ".", source);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }

        /// <summary>
        /// Copies a folder and everything in it.
        /// </summary>
        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            string[] files = Directory.GetFiles(from);
            for (int i = 0; i < files.Length; i++)
            {
                File.Copy(files[i], Path.Combine(to, Path.GetFileName(files[i])), overwrite: true);
            }
            string[] dirs = Directory.GetDirectories(from);
            for (int i = 0; i < dirs.Length; i++)
            {
                CopyFolder(dirs[i], Path.Combine(to, Path.GetFileName(dirs[i])));
            }
        }
    }
}
