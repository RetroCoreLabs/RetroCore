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
    /// <para>Only <c>roms</c> is read. Other folders of a family (<c>library</c>, <c>software</c>,
    /// <c>exports</c>) are not ROM sets and are left out.</para>
    /// </remarks>
    public sealed class RomStoreInstaller
    {
        /// <summary>Name of the folder under a family that holds the ROM sets.</summary>
        public const string RomsFolderInStore = "roms";

        /// <summary>The file in each set folder that describes the set; never copied.</summary>
        public const string SetDescriptionFile = "README.md";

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
                    if (string.Equals(relative, SetDescriptionFile, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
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
