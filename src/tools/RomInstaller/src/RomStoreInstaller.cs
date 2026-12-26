//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

namespace RetroCore.Tools.RomInstaller
{
    /// <summary>
    /// Copies the ROM files of a ROM store folder into the machines' ROMs folders.
    /// </summary>
    /// <remarks>
    /// <para><b>The store layout</b> this reads:</para>
    /// <code>
    /// STORE/
    ///   &lt;Family&gt;/                 one folder per machine family (NorskData, Commodore, Sun, ...)
    ///     roms/
    ///       &lt;Machine&gt;/            the machine's folder name in the RetroCore data folder
    ///         &lt;Set&gt;/              one ROM set: a version, or a version and a country
    ///           &lt;rom files&gt;       named as the machine's ROM lookup expects them
    ///           README.md         not copied
    /// </code>
    /// <para>Every file of every set goes to <c>MACHINES/&lt;Machine&gt;/ROMs/&lt;file&gt;</c>. Sets of
    /// one machine land in the same folder: the machine picks a file by name, size and checksum.</para>
    /// <para><b>Nothing is ever overwritten.</b> A file that is already there with the same bytes is
    /// counted as present. A file that is there with OTHER bytes is left alone and reported as a
    /// clash; the user decides which one to keep.</para>
    /// <para>Only <c>roms</c> is read by <see cref="Run"/>. Other folders of a family
    /// (<c>library</c>, <c>software</c>, <c>exports</c>) are not ROM sets and are left out.</para>
    /// <para><b>The other files</b> (drive ROMs, test data files, symbol files) have no layout that
    /// can be followed, so nothing about them is worked out from folder names. They are copied
    /// only when the store says where they go, in its install map
    /// (<see cref="StoreInstallMap"/>, the file <c>install-map.json</c> in the store's top folder):
    /// <see cref="InstallMap(StoreInstallMap, string)"/> copies them under the same rules as the ROMs, and counts them in
    /// the same numbers.</para>
    /// <para><c>README.md</c> and <c>SOURCE-NOTES.md</c> describe the files beside them; they are
    /// never copied, from a ROM set or through the install map.</para>
    /// </remarks>
    public sealed class RomStoreInstaller
    {
        /// <summary>Name of the folder under a family that holds the ROM sets.</summary>
        public const string RomsFolderInStore = "roms";

        /// <summary>The file in each set folder that describes the set; never copied.</summary>
        public const string SetDescriptionFile = "README.md";

        /// <summary>The file that says where the files of a folder came from; never copied.</summary>
        public const string SourceNotesFile = "SOURCE-NOTES.md";

        /// <summary>
        /// The first part of an install map target that means "the test data folder"
        /// (<c>TestData/CpmPrograms/</c>): the same name as the folder in the data folder.
        /// </summary>
        public const string TestDataFolderInMap = RetroCore.Abstractions.Paths.RetroCorePaths.TestDataSubfolder;

        private readonly string _storeRoot;
        private readonly string _machinesRoot;
        private readonly string _romsSubfolder;
        private readonly bool _dryRun;
        private readonly Action<string> _say;

        /// <summary>
        /// Creates an installer.
        /// </summary>
        /// <param name="storeRoot">The ROM store folder (the one that holds the family folders).</param>
        /// <param name="machinesRoot">The <c>Machines</c> folder of the RetroCore data folder.</param>
        /// <param name="romsSubfolder">The name of the ROMs folder under a machine (<c>ROMs</c>).</param>
        /// <param name="dryRun">True to only say what would be copied.</param>
        /// <param name="say">Receives one line of text per file handled.</param>
        public RomStoreInstaller(string storeRoot, string machinesRoot, string romsSubfolder, bool dryRun, Action<string> say)
        {
            _storeRoot = storeRoot ?? throw new ArgumentNullException(nameof(storeRoot));
            _machinesRoot = machinesRoot ?? throw new ArgumentNullException(nameof(machinesRoot));
            _romsSubfolder = romsSubfolder ?? throw new ArgumentNullException(nameof(romsSubfolder));
            _dryRun = dryRun;
            _say = say ?? throw new ArgumentNullException(nameof(say));
        }

        /// <summary>Files copied (or, in a dry run, that would be copied).</summary>
        public int Copied { get; private set; }

        /// <summary>Files that were already there with the same bytes.</summary>
        public int AlreadyThere { get; private set; }

        /// <summary>Files left alone because a file of that name with other bytes is there.</summary>
        public int Clashes { get; private set; }

        /// <summary>Machines that had at least one file in the store.</summary>
        public int Machines { get; private set; }

        /// <summary>
        /// Entries of the install map that could not be followed: the folder is not in the store,
        /// or no file in it fits. Such an entry is said on its own line and nothing is made up
        /// in its place.
        /// </summary>
        public int MapProblems { get; private set; }

        /// <summary>
        /// Goes through the whole store and copies every ROM file that is missing.
        /// </summary>
        /// <returns>True when there was no clash.</returns>
        /// <exception cref="DirectoryNotFoundException">The store folder does not exist.</exception>
        public bool Run()
        {
            if (!Directory.Exists(_storeRoot))
            {
                throw new DirectoryNotFoundException("The ROM store folder does not exist: " + _storeRoot);
            }

            string[] families = Directory.GetDirectories(_storeRoot);
            Array.Sort(families, StringComparer.OrdinalIgnoreCase);
            for (int f = 0; f < families.Length; f++)
            {
                string roms = Path.Combine(families[f], RomsFolderInStore);
                if (!Directory.Exists(roms))
                {
                    continue;   // .git, or a family with a library or exports only
                }

                string[] machines = Directory.GetDirectories(roms);
                Array.Sort(machines, StringComparer.OrdinalIgnoreCase);
                for (int m = 0; m < machines.Length; m++)
                {
                    InstallMachine(machines[m]);
                }
            }

            return Clashes == 0;
        }

        /// <summary>
        /// Copies the files the store's install map names (drive ROMs, test data files, symbol
        /// files) to the folders under the data folder the map gives, under the same rules as the
        /// ROMs: a file that is there with the same bytes is counted as present, one that is there
        /// with other bytes is left alone and counted as a clash, and a dry run copies nothing.
        /// </summary>
        /// <remarks>
        /// An entry whose folder is not in the store, or that fits no file, is counted in
        /// <see cref="MapProblems"/> and said on a line of its own: a map line that does nothing is
        /// a mistake in the map (or files missing from the store), never something to pass over.
        /// </remarks>
        /// <param name="map">The store's install map (<see cref="StoreInstallMap.Read"/>).</param>
        /// <param name="dataRoot">The RetroCore data folder, a full path.</param>
        /// <returns>True when no entry had a problem and no file of the map clashed.</returns>
        public bool InstallMap(StoreInstallMap map, string dataRoot)
        {
            return InstallMap(map, dataRoot, null);
        }

        /// <summary>
        /// Does the work of <see cref="InstallMap(StoreInstallMap, string)"/> with the test data
        /// folder somewhere else than in the data folder: an entry whose target starts with
        /// <c>TestData/</c> goes into <paramref name="testDataRoot"/>
        /// (<c>TestData/CpmPrograms/</c> becomes <c>&lt;testDataRoot&gt;/CpmPrograms/</c>), which is
        /// where the tests then look. Every other entry goes under the data folder as before.
        /// </summary>
        /// <remarks>
        /// The caller does not decide where the test data folder is: it passes on what
        /// <c>RetroCorePaths.GetTestDataFromEnvironment()</c> gave (the folder the environment
        /// variable <c>RETROCORE_TESTDATA</c> names, or null).
        /// </remarks>
        /// <param name="map">The store's install map (<see cref="StoreInstallMap.Read"/>).</param>
        /// <param name="dataRoot">The RetroCore data folder, a full path.</param>
        /// <param name="testDataRoot">
        /// The test data folder, a full path; null when it is <c>TestData</c> in the data folder.
        /// </param>
        /// <returns>True when no entry had a problem and no file of the map clashed.</returns>
        public bool InstallMap(StoreInstallMap map, string dataRoot, string? testDataRoot)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (string.IsNullOrWhiteSpace(dataRoot) || !Path.IsPathFullyQualified(dataRoot))
                throw new ArgumentException("The data folder must be a full path.", nameof(dataRoot));
            if (testDataRoot != null && !Path.IsPathFullyQualified(testDataRoot))
                throw new ArgumentException("The test data folder must be a full path.", nameof(testDataRoot));

            int clashesBefore = Clashes;
            int problemsBefore = MapProblems;
            IReadOnlyList<StoreInstallMapEntry> entries = map.Entries;
            for (int e = 0; e < entries.Count; e++)
            {
                InstallMapEntry(entries[e], dataRoot, testDataRoot);
            }
            return Clashes == clashesBefore && MapProblems == problemsBefore;
        }

        // One entry of the install map: the files of one store folder that fit its pattern go to
        // one folder under the data folder; or, for a target under TestData when the test data
        // folder is somewhere else (testDataRoot is not null), to that folder.
        private void InstallMapEntry(StoreInstallMapEntry entry, string dataRoot, string? testDataRoot)
        {
            string[] from = StoreInstallMap.Parts(entry.From);
            string pattern = from[from.Length - 1];
            string folder = _storeRoot;
            string folderLabel = string.Empty;
            for (int i = 0; i < from.Length - 1; i++)
            {
                folder = Path.Combine(folder, from[i]);
                folderLabel += from[i] + "/";
            }
            if (!Directory.Exists(folder))
            {
                MapProblems++;
                _say("  NOT THERE " + entry.From + "  - the store has no folder " + folder + "; nothing copied for this line of the install map");
                return;
            }

            string[] to = StoreInstallMap.Parts(entry.To);
            string target = dataRoot;
            int first = 0;
            if (testDataRoot != null && string.Equals(to[0], TestDataFolderInMap, StringComparison.OrdinalIgnoreCase))
            {
                // The test data folder is not in the data folder: it takes the place of the
                // target's first part. Any spelling of that part counts, as FolderUnder takes any
                // spelling of a folder that is there.
                target = testDataRoot;
                first = 1;
            }
            for (int i = first; i < to.Length; i++)
            {
                target = FolderUnder(target, to[i]);
            }

            string[] files = Directory.GetFiles(folder);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            bool any = false;
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileName(files[i]);
                if (IsDescriptionFile(name) || !StoreInstallMap.NameMatches(pattern, name))
                {
                    continue;
                }
                any = true;
                CopyOne(files[i], Path.Combine(target, name), folderLabel + name);
            }
            if (!any)
            {
                MapProblems++;
                _say("  NO FILE   " + entry.From + "  - no file in " + folder + " fits; nothing copied for this line of the install map");
            }
        }

        // A folder under a parent. One that is already there under another spelling of the name
        // (Roms for ROMs) is used as it is, for the reason given at RomsFolderOf.
        private static string FolderUnder(string parent, string name)
        {
            if (Directory.Exists(parent))
            {
                string[] folders = Directory.GetDirectories(parent);
                for (int i = 0; i < folders.Length; i++)
                {
                    if (string.Equals(Path.GetFileName(folders[i]), name, StringComparison.OrdinalIgnoreCase))
                    {
                        return folders[i];
                    }
                }
            }
            return Path.Combine(parent, name);
        }

        // README.md and SOURCE-NOTES.md say what the files beside them are and where they came
        // from. They are never copied into the data folder.
        private static bool IsDescriptionFile(string fileName)
        {
            return string.Equals(fileName, SetDescriptionFile, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fileName, SourceNotesFile, StringComparison.OrdinalIgnoreCase);
        }

        // One machine folder of the store: every set under it goes to the machine's ROMs folder.
        private void InstallMachine(string machineInStore)
        {
            string machine = Path.GetFileName(machineInStore);
            string target = RomsFolderOf(machine);
            bool any = false;

            string[] sets = Directory.GetDirectories(machineInStore);
            Array.Sort(sets, StringComparer.OrdinalIgnoreCase);
            for (int s = 0; s < sets.Length; s++)
            {
                string set = Path.GetFileName(sets[s]);
                string[] files = Directory.GetFiles(sets[s], "*", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string relative = Path.GetRelativePath(sets[s], files[i]);
                    if (IsDescriptionFile(Path.GetFileName(files[i])))
                    {
                        continue;   // README.md, SOURCE-NOTES.md: about the files, not one of them
                    }
                    any = true;
                    CopyOne(files[i], Path.Combine(target, relative), machine + " / " + set + " / " + relative);
                }
            }

            if (any)
            {
                Machines++;
            }
        }

        // The machine's ROMs folder. A folder that is already there under another spelling of the
        // name (Roms, roms) is used as it is: on Linux and BSD those are different folders, and the
        // machine reads the one it declared.
        private string RomsFolderOf(string machine)
        {
            string home = Path.Combine(_machinesRoot, machine);
            if (Directory.Exists(home))
            {
                string[] folders = Directory.GetDirectories(home);
                for (int i = 0; i < folders.Length; i++)
                {
                    if (string.Equals(Path.GetFileName(folders[i]), _romsSubfolder, StringComparison.OrdinalIgnoreCase))
                    {
                        return folders[i];
                    }
                }
            }
            return Path.Combine(home, _romsSubfolder);
        }

        private void CopyOne(string source, string target, string label)
        {
            if (File.Exists(target))
            {
                if (SameBytes(source, target))
                {
                    AlreadyThere++;
                    _say("  there    " + label);
                }
                else
                {
                    Clashes++;
                    _say("  CLASH    " + label + "  - a different file of this name is in " + Path.GetDirectoryName(target) + "; left as it is");
                }
                return;
            }

            Copied++;
            if (_dryRun)
            {
                _say("  would copy " + label + "  -> " + target);
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: false);
            _say("  copied   " + label + "  -> " + target);
        }

        // Byte for byte: ROM files are small, and a name and a size are not proof.
        private static bool SameBytes(string a, string b)
        {
            FileInfo fa = new FileInfo(a);
            FileInfo fb = new FileInfo(b);
            if (fa.Length != fb.Length)
            {
                return false;
            }

            using FileStream sa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read);
            using FileStream sb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> ba = stackalloc byte[4096];
            Span<byte> bb = stackalloc byte[4096];
            while (true)
            {
                int na = sa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false);
                int nb = sb.ReadAtLeast(bb, bb.Length, throwOnEndOfStream: false);
                if (na != nb)
                {
                    return false;
                }
                if (na == 0)
                {
                    return true;
                }
                if (!ba.Slice(0, na).SequenceEqual(bb.Slice(0, nb)))
                {
                    return false;
                }
            }
        }
    }
}
