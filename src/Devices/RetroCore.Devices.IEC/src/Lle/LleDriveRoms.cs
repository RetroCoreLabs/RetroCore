//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// Finds the ROM file of a real-ROM (LLE) disk drive in the user's data folder:
    /// <c>&lt;RetroCore root&gt;/Drives/&lt;model&gt;/ROMs/&lt;file&gt;</c>.
    /// </summary>
    /// <remarks>
    /// Drive ROMs are Commodore copyright and are not shipped; the user puts them in the data
    /// folder. <see cref="RetroCorePaths"/> has per-machine homes only, so the drives use a
    /// <c>Drives/&lt;model&gt;</c> folder under the same root. One place for every drive model:
    /// a new model passes its own folder name, file names and ROM size.
    /// </remarks>
    public static class LleDriveRoms
    {
        // ── Constants ──

        /// <summary>Folder under the RetroCore root that holds one folder per drive model.</summary>
        public const string DrivesFolder = "Drives";

        /// <summary>Folder under a drive model's folder that holds its ROM files.</summary>
        public const string RomsSubfolder = "ROMs";

        // ── Public methods ──

        /// <summary>The ROM folder of a drive model under the user's RetroCore root.</summary>
        /// <param name="driveModelFolder">The model's folder name, e.g. <c>1571</c>.</param>
        /// <returns>The full path of <c>&lt;root&gt;/Drives/&lt;model&gt;/ROMs</c> (it may not exist).</returns>
        public static string RomFolder(string driveModelFolder)
        {
            return RomFolder(RetroCorePaths.GetRoot(), driveModelFolder);
        }

        /// <summary>The ROM folder of a drive model under a given root.</summary>
        /// <param name="root">The RetroCore data root.</param>
        /// <param name="driveModelFolder">The model's folder name, e.g. <c>1571</c>.</param>
        /// <returns>The full path of <c>&lt;root&gt;/Drives/&lt;model&gt;/ROMs</c> (it may not exist).</returns>
        public static string RomFolder(string root, string driveModelFolder)
        {
            return Path.Combine(root, DrivesFolder, driveModelFolder, RomsSubfolder);
        }

        /// <summary>
        /// Says in plain words that a drive's ROM is not installed: the drive, the file names
        /// wanted, the size and the folder searched. One text for every drive model.
        /// </summary>
        /// <param name="driveName">The drive's name for the user, e.g. "Commodore 1571 disk drive".</param>
        /// <param name="driveModelFolder">The model's folder name, e.g. <c>1571</c>.</param>
        /// <param name="fileNames">The file names the drive accepts.</param>
        /// <param name="romSize">The size a good image has, in bytes.</param>
        /// <returns>The text.</returns>
        public static string DescribeMissingRom(string driveName, string driveModelFolder, string[] fileNames, int romSize)
        {
            return "The " + driveName + " needs its ROM and none is installed. Wanted: "
                + string.Join(" or ", fileNames)
                + " (" + romSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes) in: "
                + RomFolder(driveModelFolder) + ".";
        }

        /// <summary>
        /// Reads a drive model's ROM from the user's data folder: the first of
        /// <paramref name="fileNames"/> that exists, can be read and has exactly
        /// <paramref name="romSize"/> bytes.
        /// </summary>
        /// <param name="driveModelFolder">The model's folder name, e.g. <c>1571</c>.</param>
        /// <param name="fileNames">File names to try, in order.</param>
        /// <param name="romSize">The size a good image must have, in bytes.</param>
        /// <returns>The ROM bytes, or <see langword="null"/> when no file fits.</returns>
        public static byte[]? Find(string driveModelFolder, string[] fileNames, int romSize)
        {
            return FindIn(RomFolder(driveModelFolder), fileNames, romSize);
        }

        /// <summary>
        /// Reads a ROM from a given folder: the first of <paramref name="fileNames"/> that exists,
        /// can be read and has exactly <paramref name="romSize"/> bytes. A file of another size,
        /// or one that cannot be read, is passed over (a wrong file dropped in the folder must not
        /// stop the next name from being tried).
        /// </summary>
        /// <param name="romFolder">The folder to look in.</param>
        /// <param name="fileNames">File names to try, in order.</param>
        /// <param name="romSize">The size a good image must have, in bytes.</param>
        /// <returns>The ROM bytes, or <see langword="null"/> when no file fits.</returns>
        public static byte[]? FindIn(string romFolder, string[] fileNames, int romSize)
        {
            for (int i = 0; i < fileNames.Length; i++)
            {
                string path = Path.Combine(romFolder, fileNames[i]);
                if (!File.Exists(path))
                {
                    continue;
                }
                try
                {
                    byte[] data = File.ReadAllBytes(path);
                    if (data.Length == romSize)
                    {
                        return data;
                    }
                }
                catch (IOException)
                {
                    // Unreadable file — try the next candidate.
                }
                catch (UnauthorizedAccessException)
                {
                    // No access — try the next candidate.
                }
            }
            return null;
        }
    }
}
