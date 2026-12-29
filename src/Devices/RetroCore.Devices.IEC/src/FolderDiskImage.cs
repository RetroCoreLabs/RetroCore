//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Presents a host folder as a virtual CBM disk: every file in the folder
    /// becomes a PRG directory entry, so a guest can <c>LOAD"$",8</c> to list it
    /// and <c>LOAD"name",8</c> to load a program straight from disk.
    /// </summary>
    /// <remarks>
    /// Names are upcased and truncated to 16 PETSCII characters; block counts are
    /// the file size rounded up to 254-byte blocks. The folder is re-scanned on
    /// each <see cref="Directory"/> call so dropping a file in is picked up live.
    ///
    /// Two file forms are recognised:
    ///  - plain host files (<c>prog.prg</c>, <c>data.bin</c>): a <c>.prg</c>
    ///    extension is stripped for the displayed name, so a guest loads it by the
    ///    bare name (<c>LOAD"PROG",8</c>) just like a real 1541. <see cref="ReadFile"/>
    ///    also accepts the name with the <c>.prg</c> suffix as a host convenience.
    ///  - PC64 single-file containers (<c>prog.p00</c>, <c>.s00</c>, <c>.u00</c>,
    ///    <c>.r00</c>, <c>.d00</c>): a 26-byte header (<c>C64File</c> signature +
    ///    the original 16-character CBM name + REL record size). The entry is listed
    ///    under its embedded CBM name and type (so the true name survives, even with
    ///    characters a host filename can't carry), and the header is stripped on read
    ///    so a PRG container loads exactly like a plain <c>.prg</c>.
    ///
    /// Files are written the same two ways: a program with a name every host can hold becomes
    /// <c>name.prg</c>; every other type, and a name with a character a host file name cannot
    /// have, becomes a PC64 container, as nothing else keeps the type and the name.
    ///
    /// The folder is the user's own, so a guest may delete, rename and copy single files in it
    /// but not format it (<see cref="Format"/>).
    /// </remarks>
    public sealed class FolderDiskImage : IDiskImage, IWritableDiskImage
    {
        private const int BlockSize = 254;
        private const string PrgExtension = ".prg";

        private readonly string _path;

        /// <summary>Wrap a host folder as a disk image.</summary>
        /// <param name="path">The folder path.</param>
        public FolderDiskImage(string path)
        {
            _path = path;
        }

        /// <inheritdoc/>
        public string DiskName
        {
            get
            {
                string name = new DirectoryInfo(_path).Name.ToUpperInvariant();
                return name.Length > 16 ? name.Substring(0, 16) : name;
            }
        }

        /// <inheritdoc/>
        public string DiskId => "00";

        /// <inheritdoc/>
        public string DosType => "2A";

        /// <inheritdoc/>
        public int BlocksFree => 0;

        /// <inheritdoc/>
        public IReadOnlyList<CbmFileEntry> Directory()
        {
            string[] files = HostFiles();
            List<CbmFileEntry> entries = new List<CbmFileEntry>(files.Length);
            for (int i = 0; i < files.Length; i++)
            {
                entries.Add(EntryOf(files[i]));
            }
            return entries;
        }

        /// <inheritdoc/>
        public CbmFileEntry? FindFile(string pattern)
        {
            string? path = FindHostFile(pattern);
            return path == null ? null : EntryOf(path);
        }

        /// <inheritdoc/>
        public byte[]? ReadFile(string name)
        {
            string? path = FindHostFile(name);
            if (path == null)
            {
                return null;
            }
            ResolveEntry(path, out _, out _, out int dataOffset);
            byte[] all = File.ReadAllBytes(path);

            // Behind a PC64 header are the raw CBM file bytes (for a PRG: 2-byte load address
            // and program), exactly like a .prg.
            return dataOffset < all.Length ? all.AsSpan(dataOffset).ToArray() : Array.Empty<byte>();
        }

        /// <inheritdoc/>
        public bool WriteFile(string name, byte[] fileData, CbmFileType type = CbmFileType.PRG)
        {
            string cbmName = CbmFileName.Shorten(WithoutPrg(name ?? string.Empty));
            if (cbmName.Length == 0 || fileData == null || !System.IO.Directory.Exists(_path))
            {
                return false;
            }

            // An old file of the same name goes only after the new one is there. When both have
            // the same host name, writing the new one replaces it.
            string? old = FindExactHostFile(cbmName);
            string path = NewHostPath(cbmName, type, old);
            byte[] bytes = fileData;
            if (!path.EndsWith(PrgExtension, StringComparison.OrdinalIgnoreCase))
            {
                bytes = Pc64Container.Wrap(cbmName, fileData);
            }
            try
            {
                File.WriteAllBytes(path, bytes);
                if (old != null && old != path)
                {
                    File.Delete(old);
                }
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public bool AppendFile(string name, byte[] moreData)
        {
            string? path = FindExactHostFile(name);
            if (path == null || moreData == null)
            {
                return false;
            }
            try
            {
                using (FileStream file = new FileStream(path, FileMode.Append, FileAccess.Write))
                {
                    file.Write(moreData, 0, moreData.Length);
                }
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public int Scratch(string pattern, CbmFileType? type = null)
        {
            string wanted = WithoutPrg(pattern);
            string[] files = HostFiles();
            int count = 0;
            bool failed = false;
            for (int i = 0; i < files.Length; i++)
            {
                CbmFileEntry entry = EntryOf(files[i]);
                if (entry.Locked || (type != null && entry.Type != type) || !CbmFileName.Matches(entry.Name, wanted))
                {
                    continue;
                }
                try
                {
                    File.Delete(files[i]);
                    count++;
                }
                catch (IOException)
                {
                    failed = true;
                }
                catch (UnauthorizedAccessException)
                {
                    failed = true;
                }
            }
            return failed ? -1 : count;
        }

        /// <inheritdoc/>
        public bool Rename(string oldName, string newName)
        {
            string? path = FindExactHostFile(oldName);
            string cbmName = CbmFileName.Shorten(WithoutPrg(newName));
            if (path == null || cbmName.Length == 0)
            {
                return false;
            }
            ResolveEntry(path, out _, out CbmFileType type, out int dataOffset);
            try
            {
                if (dataOffset == 0 && IsHostName(cbmName))
                {
                    File.Move(path, Path.Combine(_path, cbmName + PrgExtension));
                    return true;
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            // The name of a container is inside it, and a name the host cannot hold needs one:
            // the file is written again under the new name and the old one removed.
            try
            {
                byte[] all = File.ReadAllBytes(path);
                if (!WriteFile(cbmName, all.AsSpan(Math.Min(dataOffset, all.Length)).ToArray(), type))
                {
                    return false;
                }
                File.Delete(path);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <inheritdoc/>
        /// <remarks>A folder has no map of free blocks, so there is nothing to do.</remarks>
        public bool Validate(out int track, out int sector)
        {
            track = 0;
            sector = 0;
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Always refused: it would delete every file in a folder of the user's own computer,
        /// also those that have nothing to do with the emulated machine.
        /// </remarks>
        public bool Format(string name, string? id) => false;

        private string[] HostFiles()
        {
            if (!System.IO.Directory.Exists(_path))
            {
                return Array.Empty<string>();
            }
            string[] files = System.IO.Directory.GetFiles(_path);

            // By name, and names that differ only in capital letters always in the same order.
            Array.Sort(files, CompareHostNames);
            return files;
        }

        private static int CompareHostNames(string a, string b)
        {
            int order = string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            return order != 0 ? order : string.CompareOrdinal(a, b);
        }

        // The first file that matches. The directory shows names without .prg, so a request is
        // taken with or without it: LOAD"PROG" and LOAD"PROG.PRG" both find "prog.prg".
        private string? FindHostFile(string pattern)
        {
            string wanted = WithoutPrg(pattern);
            string[] files = HostFiles();
            for (int i = 0; i < files.Length; i++)
            {
                ResolveEntry(files[i], out string cbmName, out _, out _);
                if (CbmFileName.Matches(cbmName, wanted))
                {
                    return files[i];
                }
            }
            return null;
        }

        // The file with exactly this name; * and ? are plain characters here.
        private string? FindExactHostFile(string name)
        {
            string wanted = CbmFileName.Shorten(WithoutPrg(name));
            string[] files = HostFiles();
            for (int i = 0; i < files.Length; i++)
            {
                ResolveEntry(files[i], out string cbmName, out _, out _);
                if (string.Equals(cbmName, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return files[i];
                }
            }
            return null;
        }

        private static string WithoutPrg(string name)
        {
            return name.EndsWith(PrgExtension, StringComparison.OrdinalIgnoreCase)
                ? name.Substring(0, name.Length - PrgExtension.Length)
                : name;
        }

        // A file marked read-only on the host shows as locked, which keeps it from being
        // deleted by a guest.
        private static CbmFileEntry EntryOf(string path)
        {
            ResolveEntry(path, out string cbmName, out CbmFileType type, out int dataOffset);
            long length = Math.Max(0, new FileInfo(path).Length - dataOffset);
            int blocks = (int)((length + (BlockSize - 1)) / BlockSize);
            return new CbmFileEntry(cbmName, type, blocks, locked: HostImageFile.IsMarkedReadOnly(path));
        }

        // Where a file goes. The place of the old file of that name is used again when it is of
        // the same kind, so "demo.PRG" is not joined by a second "DEMO.prg".
        private string NewHostPath(string cbmName, CbmFileType type, string? old)
        {
            bool plain = type == CbmFileType.PRG && IsHostName(cbmName);
            if (old != null)
            {
                ResolveEntry(old, out _, out CbmFileType oldType, out int dataOffset);
                bool oldIsPlain = dataOffset == 0 && old.EndsWith(PrgExtension, StringComparison.OrdinalIgnoreCase);
                if (oldType == type && (plain ? oldIsPlain : dataOffset != 0))
                {
                    return old;
                }
            }
            if (plain)
            {
                return Path.Combine(_path, cbmName + PrgExtension);
            }

            System.Text.StringBuilder host = new System.Text.StringBuilder(cbmName.Length);
            for (int i = 0; i < cbmName.Length; i++)
            {
                host.Append(IsHostCharacter(cbmName[i]) ? cbmName[i] : '_');
            }
            string start = Path.Combine(_path, host.ToString().Trim(' ', '.') + "." + Pc64Container.LetterOf(type));
            for (int number = 0; ; number++)
            {
                // Two digits is the PC64 rule; the 101st file of one name goes over the last.
                string path = start + number.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                if (number == 99 || !File.Exists(path))
                {
                    return path;
                }
            }
        }

        // Whether "name.prg" can be made on every host and comes back as the same CBM name.
        private static bool IsHostName(string name)
        {
            for (int i = 0; i < name.Length; i++)
            {
                if (!IsHostCharacter(name[i]))
                {
                    return false;
                }
            }
            return name.Length > 0 && name[0] != ' ' && name[0] != '.' && name[name.Length - 1] != ' ';
        }

        // The characters Windows does not allow in a file name are left out on every host, so
        // a folder can be moved between computers.
        private static bool IsHostCharacter(char c)
        {
            return c >= ' ' && c < (char)0x7F && "<>:\"/\\|?*".IndexOf(c) < 0;
        }

        // Resolve a host file into its CBM directory representation: the listed name,
        // file type, and the byte offset at which the CBM file data starts (0 for a
        // plain file, 26 for a PC64 container).
        private static void ResolveEntry(string path, out string cbmName, out CbmFileType type, out int dataOffset)
        {
            if (TryReadPc64Header(path, out string embeddedName, out CbmFileType pc64Type))
            {
                cbmName = embeddedName;
                type = pc64Type;
                dataOffset = Pc64Container.HeaderSize;
                return;
            }

            cbmName = DisplayName(Path.GetFileName(path));
            type = CbmFileType.PRG;
            dataOffset = 0;
        }

        // Read a PC64 (.P00/.S00/...) container header. Returns false (and leaves the
        // file as a plain host file) unless the extension matches the PC64 pattern AND
        // the "C64File" signature is present.
        private static bool TryReadPc64Header(string path, out string cbmName, out CbmFileType type)
        {
            cbmName = string.Empty;
            type = CbmFileType.PRG;

            if (!Pc64Container.TryGetTypeFromExtension(Path.GetExtension(path), out CbmFileType extType))
            {
                return false;
            }

            byte[] header = new byte[Pc64Container.HeaderSize];
            try
            {
                using FileStream fs = File.OpenRead(path);
                if (fs.Read(header, 0, header.Length) < header.Length)
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return false;
            }

            cbmName = Pc64Container.ReadName(header);
            type = extType;
            return cbmName.Length > 0;
        }

        private static string DisplayName(string fileName)
        {
            return CbmFileName.Shorten(WithoutPrg(fileName).ToUpperInvariant());
        }
    }
}
