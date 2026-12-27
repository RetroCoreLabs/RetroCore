//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The ROM files a test needs, taken through the ROM lookup (RomManager) and nowhere else.
//
// This file is compiled into every test project that uses NUnit and RetroCore.Machines.Base
// (see eng/build/TestRoms.targets), so there is one copy of the code.
//
// WHY IT EXISTS. No ROM bytes are kept in the source code. A machine gets its ROMs from the
// user's data folder (<data folder>/Machines/<machine>/ROMs), and so does a test. The data
// folder is the one the programs use, found by one rule on every operating system: the folder the
// environment variable RETROCORE_HOME names, else the folder the pointer file data-root.json in
// the user's RetroCore folder (%USERPROFILE%\RetroCore, ~/RetroCore) names, else that folder
// itself (RetroCorePaths.ResolveUserDataRoot). When a
// required ROM is not there the test FAILS, with one standard text that names the machine, the
// slot, the files wanted and the folders searched. A test is never skipped for a missing ROM:
// a skipped test looks green and proves nothing.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Gives a test the ROMs of a machine through the ROM lookup (<see cref="RomManager"/>), and
    /// fails the test with one standard text when a ROM it needs is not installed.
    /// </summary>
    /// <remarks>
    /// <para><see cref="Require"/>, <see cref="Bytes(Type, string)"/> and <see cref="VersionBytes"/> look where the machine itself will look:
    /// the data folder in use (<see cref="RetroCorePaths.GetRoot"/>), which is the user's own data
    /// folder unless the test gave a temporary one. The user's own data folder is found by the one
    /// rule the programs follow (<see cref="RetroCorePaths.ResolveUserDataRoot()"/>), the same on
    /// Windows, WSL, Linux, macOS and GitHub Actions: the folder the environment variable
    /// <c>RETROCORE_HOME</c> names, else the folder the pointer file <c>data-root.json</c> in
    /// <c>%USERPROFILE%\RetroCore</c> (<c>~/RetroCore</c>) names, else that folder itself.</para>
    /// <para><see cref="DriveRomBytes"/> does the same for the ROM of a drive, which is not a
    /// machine and has its own folder (<c>&lt;data folder&gt;/Drives/&lt;drive&gt;/ROMs</c>).</para>
    /// <para><see cref="InstalledFolder"/>, <see cref="MachineRomFolder"/> and
    /// <see cref="MachineRomBySha1"/> read the same data folder in use, for the files the ROM
    /// lookup has no slot for: a folder of disk images, the ROM of a drive that is handed to the
    /// drive as a file, one known version of a ROM that the machine declares no version line
    /// for.</para>
    /// <para><see cref="CopyInto(string, Type)"/> is for a test that runs in a temporary data
    /// folder: it reads the user's own data folder and copies the files into the temporary one.
    /// Nothing here ever writes into the user's own data folder.</para>
    /// </remarks>
    internal static class TestRoms
    {
        /// <summary>The sentence that ends every "ROM not installed" text.</summary>
        public const string ClosingSentence = "Put the file there to run this test.";

        /// <summary>
        /// The folder under the data folder that holds one folder per drive
        /// (<c>&lt;data folder&gt;/Drives/&lt;drive&gt;/ROMs</c>).
        /// </summary>
        private const string DrivesSubfolder = "Drives";

        /// <summary>
        /// Runs the ROM lookup for a machine and fails the test when a required slot has no good
        /// file.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        public static void Require(Type machineType)
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(machineType);
            FailOnMissingRequired(machineType, report);
        }

        /// <summary>
        /// Gives the bytes of one ROM slot of a machine, and fails the test when the slot has no
        /// good file, whether the machine marks the slot as required or not.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <param name="slot">The slot name, as in the machine's <c>[MachineRom]</c> line.</param>
        /// <returns>The ROM bytes.</returns>
        public static byte[] Bytes(Type machineType, string slot)
        {
            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(machineType);
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult result = report[i];
                if (!string.Equals(result.Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!result.IsSatisfied)
                {
                    Assert.Fail(Describe(machineType, result));
                }
                return result.Data;
            }

            Assert.Fail(MachineName(machineType) + " declares no ROM slot named '" + slot + "'.");
            return Array.Empty<byte>();
        }

        /// <summary>
        /// Gives the bytes of a ROM the test (or the machine's own code) looked up itself, and
        /// fails the test with the standard text when that lookup found no good file.
        /// </summary>
        /// <remarks>
        /// For a ROM a machine does not find through the plain lookup of its own ROM folder: for
        /// example one ROM file shared by two models, which each model looks for in its own
        /// folder and then in the other model's. The caller runs the same lookup the machine
        /// runs and hands the result in, so the test and the machine agree on where the file is.
        /// </remarks>
        /// <param name="machineType">The machine class, for the text.</param>
        /// <param name="result">The lookup's result for the slot.</param>
        /// <returns>The ROM bytes.</returns>
        public static byte[] Bytes(Type machineType, RomSlotResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (!result.IsSatisfied)
            {
                Assert.Fail(Describe(machineType, result));
            }
            return result.Data;
        }

        /// <summary>
        /// Gives the bytes of one known version of a ROM slot (a <c>[MachineRomVariant]</c> line of
        /// the machine), found in the machine's ROM folder by its checksum whatever the file's
        /// name. Fails the test when no file there holds that version.
        /// </summary>
        /// <remarks>
        /// The file is matched by its checksum alone, so the slot's usual file counts too when it
        /// holds that version.
        /// </remarks>
        /// <param name="machineType">The machine class.</param>
        /// <param name="slot">The slot name, as in the machine's <c>[MachineRom]</c> line.</param>
        /// <param name="version">The version's short name, as in its <c>[MachineRomVariant]</c> line.</param>
        /// <returns>The ROM bytes of that version.</returns>
        public static byte[] VersionBytes(Type machineType, string slot, string version)
        {
            MachineRomAttribute? rom = MachineRomAttribute.Find(machineType, slot);
            if (rom == null)
            {
                Assert.Fail(MachineName(machineType) + " declares no ROM slot named '" + slot + "'.");
                return Array.Empty<byte>();
            }
            MachineRomVariantAttribute[] known = RomVariantCatalogue.KnownVariants(machineType, slot);
            string sha1 = string.Empty;
            for (int i = 0; i < known.Length; i++)
            {
                if (string.Equals(known[i].Id, version, StringComparison.OrdinalIgnoreCase))
                {
                    sha1 = known[i].Sha1;
                }
            }
            if (sha1.Length == 0)
            {
                Assert.Fail(MachineName(machineType) + " declares no version named '" + version + "' for ROM slot '" + slot + "'.");
                return Array.Empty<byte>();
            }

            // The usual file first (the catalogue's first entry), then every other file it found.
            IReadOnlyList<RomVariantChoice> present = RomVariantCatalogue.FindPresent(machineType, slot);
            for (int i = 0; i < present.Count; i++)
            {
                if (present[i].Path != null && string.Equals(present[i].Sha1, sha1, StringComparison.OrdinalIgnoreCase))
                {
                    return present[i].Data;
                }
            }

            string folders = string.Join("; ", MachineRomAttribute.SearchFolders(machineType, RetroCorePaths.GetMachineHome(machineType), rom.MediaType));
            Assert.Fail("ROM not installed. Machine: " + MachineName(machineType)
                + ". Slot: " + slot
                + ", version " + version
                + ". No file with SHA-1 " + sha1 + " found in: " + folders
                + ". " + ClosingSentence);
            return Array.Empty<byte>();
        }

        /// <summary>
        /// Gives the bytes of the ROM of a drive (a disk drive with its own processor, such as the
        /// Commodore 1571), and fails the test when no good file is installed.
        /// </summary>
        /// <remarks>
        /// <para>A drive is not a machine: it has no <c>[MachineRom]</c> lines and the ROM lookup
        /// (<see cref="RomManager"/>) does not know it. Its ROM is in the data folder in use, in
        /// <c>&lt;data folder&gt;/Drives/&lt;driveFolder&gt;/ROMs</c>, which is where the drive's own
        /// code looks (for the 1571: <c>Lle1571Drive</c>).</para>
        /// <para>The file names are tried in the order given. The first file that is there and has
        /// the wanted size is the answer; a file of another size is passed over, and named in the
        /// text when nothing good is found.</para>
        /// </remarks>
        /// <param name="driveName">The drive's name for the text, for example "Commodore 1571 disk drive".</param>
        /// <param name="driveFolder">The drive's folder name under <c>Drives</c>, for example "1571".</param>
        /// <param name="fileNames">The file names the drive accepts, in the order it tries them.</param>
        /// <param name="size">The size a good ROM file has, in bytes.</param>
        /// <returns>The ROM bytes.</returns>
        public static byte[] DriveRomBytes(string driveName, string driveFolder, IReadOnlyList<string> fileNames, int size)
        {
            if (string.IsNullOrWhiteSpace(driveName)) throw new ArgumentException("The drive's name is required.", nameof(driveName));
            if (string.IsNullOrWhiteSpace(driveFolder)) throw new ArgumentException("The drive's folder name is required.", nameof(driveFolder));
            if (fileNames == null) throw new ArgumentNullException(nameof(fileNames));
            if (fileNames.Count == 0) throw new ArgumentException("At least one file name is required.", nameof(fileNames));

            string folder = Path.Combine(RetroCorePaths.GetRoot(), DrivesSubfolder, driveFolder, RetroCorePaths.RomsSubfolder);
            string wrongSize = string.Empty;
            for (int i = 0; i < fileNames.Count; i++)
            {
                string path = Path.Combine(folder, fileNames[i]);
                if (!File.Exists(path))
                {
                    continue;
                }
                byte[] data = File.ReadAllBytes(path);
                if (data.Length == size)
                {
                    return data;
                }
                wrongSize += " " + fileNames[i] + " is there but is " + data.Length + " bytes.";
            }

            Assert.Fail("ROM not installed. Drive: " + driveName
                + ". Wanted: " + string.Join(" or ", fileNames)
                + " (" + size + " bytes) in: " + folder
                + "." + wrongSize
                + " " + ClosingSentence);
            return Array.Empty<byte>();
        }

        /// <summary>
        /// For a test that runs in a temporary data folder: looks the machine's ROM slots up in the
        /// user's own data folder and copies each file found into
        /// <c>&lt;tempDataRoot&gt;/Machines/&lt;FolderName&gt;/ROMs</c>. Fails the test when a required
        /// slot has no good file.
        /// </summary>
        /// <remarks>
        /// The user's own data folder is taken from <see cref="RetroCorePaths.ResolveUserDataRoot()"/>,
        /// because <see cref="RetroCorePaths.GetRoot"/> already names the temporary folder at that
        /// moment. It is the one rule the programs follow too: the environment variable
        /// <c>RETROCORE_HOME</c>, else the folder the pointer file names, else the fixed folder
        /// <c>RetroCore</c> in the user's own folder. So this method reads the ROMs from the same
        /// folder the programs use, on every operating system. (Until 2026-12-26 it read the
        /// platform's own folder, <see cref="RetroCorePaths.GetPlatformRoot"/>, and did not see the
        /// ROMs on a PC whose pointer file named another folder.)
        /// </remarks>
        /// <param name="tempDataRoot">The temporary data folder of the test, a full path.</param>
        /// <param name="machineType">The machine class.</param>
        public static void CopyInto(string tempDataRoot, Type machineType)
        {
            CopyInto(tempDataRoot, machineType, RetroCorePaths.ResolveUserDataRoot());
        }

        /// <summary>
        /// Does the work of <see cref="CopyInto(string, Type)"/> with the data folder to read
        /// given by the caller, so this class's own tests can use a temporary folder for it.
        /// </summary>
        /// <param name="tempDataRoot">The temporary data folder to copy into, a full path.</param>
        /// <param name="machineType">The machine class.</param>
        /// <param name="sourceDataRoot">The data folder to read the ROMs from, a full path.</param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="tempDataRoot"/> is not a full path, or is the folder the
        /// ROMs are read from or a folder inside it.
        /// </exception>
        public static void CopyInto(string tempDataRoot, Type machineType, string sourceDataRoot)
        {
            if (machineType == null) throw new ArgumentNullException(nameof(machineType));
            if (string.IsNullOrWhiteSpace(tempDataRoot) || !Path.IsPathFullyQualified(tempDataRoot))
                throw new ArgumentException("The temporary data folder must be a full path.", nameof(tempDataRoot));
            if (string.IsNullOrWhiteSpace(sourceDataRoot) || !Path.IsPathFullyQualified(sourceDataRoot))
                throw new ArgumentException("The data folder to read must be a full path.", nameof(sourceDataRoot));

            // Never write into the folder the ROMs are read from: for the public overload that is
            // the user's own data folder.
            string target = WithEndSeparator(Path.GetFullPath(tempDataRoot));
            string source = WithEndSeparator(Path.GetFullPath(sourceDataRoot));
            if (target.StartsWith(source, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The folder to copy into is the data folder the ROMs are read from, or inside it: " + tempDataRoot, nameof(tempDataRoot));

            string folderName = RetroCorePaths.GetMachineFolderName(machineType);
            string sourceHome = Path.Combine(sourceDataRoot, RetroCorePaths.MachinesSubfolder, folderName);
            string targetHome = Path.Combine(tempDataRoot, RetroCorePaths.MachinesSubfolder, folderName);
            string targetRoms = Path.Combine(targetHome, RetroCorePaths.RomsSubfolder);

            IReadOnlyList<RomSlotResult> report = RomManager.Resolve(machineType, null, sourceHome);
            FailOnMissingRequired(machineType, report);

            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult result = report[i];
                if (!result.IsSatisfied || result.ResolvedPath == null)
                {
                    continue;
                }
                Directory.CreateDirectory(targetRoms);
                File.Copy(result.ResolvedPath, Path.Combine(targetRoms, Path.GetFileName(result.ResolvedPath)), overwrite: true);
            }

            // The copy is only good when the lookup finds the same slots in the temporary folder.
            // A file named by an override line (roms.override.json) can have a name the slot does
            // not list; then the lookup does not find the copy, and that is said here.
            IReadOnlyList<RomSlotResult> copied = RomManager.Resolve(machineType, null, targetHome);
            FailOnMissingRequired(machineType, copied);
        }

        /// <summary>
        /// Gives the full path of a folder of installed files in the data folder in use, by the
        /// folder's place under the data folder (for example <c>Drives/1581/ROMs</c> or
        /// <c>Machines/C128/Disks/GEOS128</c>), and fails the test with the standard text when
        /// none of the named files is in it. Never returns without a folder.
        /// </summary>
        /// <param name="owner">What the files belong to, for the text (a machine or a drive).</param>
        /// <param name="folderUnderDataRoot">The folder's path under the data folder.</param>
        /// <param name="fileNames">The file names that count; one of them must be there.</param>
        /// <returns>The full path of the folder.</returns>
        public static string InstalledFolder(string owner, string folderUnderDataRoot, params string[] fileNames)
        {
            string folder = Path.Combine(RetroCorePaths.GetRoot(), folderUnderDataRoot);
            for (int f = 0; f < fileNames.Length; f++)
            {
                if (File.Exists(Path.Combine(folder, fileNames[f])))
                {
                    return folder;
                }
            }
            Assert.Fail("ROM not installed. Machine: " + owner
                + ". File: " + string.Join(" or ", fileNames)
                + ". Searched: " + folder
                + ". " + ClosingSentence);
            return string.Empty;
        }

        /// <summary>
        /// Gives the ROM folder of a machine in the data folder in use
        /// (<c>Machines/&lt;machine&gt;/ROMs</c>), and fails the test with the standard text when
        /// the named file is not in it. For a test that reads ROM files by name.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <param name="fileName">A file the folder must hold.</param>
        /// <returns>The full path of the ROM folder.</returns>
        public static string MachineRomFolder(Type machineType, string fileName)
        {
            return InstalledFolder(MachineName(machineType), MachineRomFolderUnderDataRoot(machineType), fileName);
        }

        /// <summary>
        /// Gives the bytes of the file in a machine's ROM folder (data folder in use) that has
        /// the given SHA-1, whatever the file is called, and fails the test with the standard
        /// text when no file there has it. For a test that needs one known version of a ROM for
        /// which the machine has no <c>[MachineRomVariant]</c> line (with such a line,
        /// <see cref="VersionBytes"/> is the call).
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <param name="what">What the file is, for the text (for example "Norwegian KERNAL").</param>
        /// <param name="sha1">The SHA-1 of the wanted file, 40 hexadecimal digits.</param>
        /// <returns>The ROM bytes.</returns>
        public static byte[] MachineRomBySha1(Type machineType, string what, string sha1)
        {
            string folder = Path.Combine(RetroCorePaths.GetRoot(), MachineRomFolderUnderDataRoot(machineType));
            if (Directory.Exists(folder))
            {
                string[] files = Directory.GetFiles(folder);
                Array.Sort(files, StringComparer.Ordinal);
                for (int f = 0; f < files.Length; f++)
                {
                    byte[] data = File.ReadAllBytes(files[f]);
                    if (string.Equals(Convert.ToHexString(SHA1.HashData(data)), sha1, StringComparison.OrdinalIgnoreCase))
                    {
                        return data;
                    }
                }
            }
            Assert.Fail("ROM not installed. Machine: " + MachineName(machineType)
                + ". File: " + what
                + ". No file with SHA-1 " + sha1 + " found in: " + folder
                + ". " + ClosingSentence);
            return Array.Empty<byte>();
        }

        /// <summary>
        /// Gives a machine's ROM folder as a path under a data folder.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <returns><c>Machines/&lt;machine&gt;/ROMs</c>.</returns>
        private static string MachineRomFolderUnderDataRoot(Type machineType)
        {
            return Path.Combine(
                RetroCorePaths.MachinesSubfolder,
                RetroCorePaths.GetMachineFolderName(machineType),
                RetroCorePaths.RomsSubfolder);
        }

        /// <summary>
        /// Fails the test when a required slot of the report has no good file.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <param name="report">The lookup's result, one entry per slot.</param>
        private static void FailOnMissingRequired(Type machineType, IReadOnlyList<RomSlotResult> report)
        {
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].IsCritical)
                {
                    Assert.Fail(Describe(machineType, report[i]));
                }
            }
        }

        /// <summary>
        /// Builds the standard text for a slot with no good file: the machine, the slot, the
        /// lookup's own message (it names the files wanted and the folders searched), and the
        /// closing sentence.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <param name="result">The lookup's result for the slot.</param>
        /// <returns>The text.</returns>
        private static string Describe(Type machineType, RomSlotResult result)
        {
            return "ROM not installed. Machine: " + MachineName(machineType)
                + ". Slot: " + result.Slot
                + ". " + result.Message
                + ". " + ClosingSentence;
        }

        /// <summary>
        /// Gives the machine's name for a message: the display name of its <c>[Machine]</c> line,
        /// or the class name when it has none.
        /// </summary>
        /// <param name="machineType">The machine class.</param>
        /// <returns>The name.</returns>
        private static string MachineName(Type machineType)
        {
            MachineAttribute? attribute = machineType.GetCustomAttribute<MachineAttribute>(inherit: false);
            if (attribute != null && !string.IsNullOrEmpty(attribute.DisplayName))
            {
                return attribute.DisplayName + " (" + machineType.Name + ")";
            }
            return machineType.Name;
        }

        /// <summary>
        /// Gives a folder path that ends in a separator, so "is inside" can be asked with a
        /// starts-with and <c>C:\data2</c> is not taken to be inside <c>C:\data</c>.
        /// </summary>
        /// <param name="folder">The folder, a full path.</param>
        /// <returns>The path, ending in one separator.</returns>
        private static string WithEndSeparator(string folder)
        {
            string trimmed = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmed + Path.DirectorySeparatorChar;
        }
    }
}
