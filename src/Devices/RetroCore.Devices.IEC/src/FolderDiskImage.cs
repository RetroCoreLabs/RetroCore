//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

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
    /// </remarks>
    public sealed class FolderDiskImage : IDiskImage, IWritableDiskImage
    {
        private const int BlockSize = 254;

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
            List<CbmFileEntry> entries = new List<CbmFileEntry>();
            if (!System.IO.Directory.Exists(_path))
            {
                return entries;
            }

            string[] files = System.IO.Directory.GetFiles(_path);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                ResolveEntry(files[i], out string cbmName, out CbmFileType type, out int dataOffset);
                long dataLen = new FileInfo(files[i]).Length - dataOffset;
                if (dataLen < 0)
                {
                    dataLen = 0;
                }
                int blocks = (int)((dataLen + (BlockSize - 1)) / BlockSize);
                entries.Add(new CbmFileEntry(cbmName, type, blocks));
            }
            return entries;
        }

        /// <inheritdoc/>
        public byte[]? ReadFile(string name)
        {
            if (!System.IO.Directory.Exists(_path))
            {
                return null;
            }

            // The directory shows names with a .prg extension stripped, so accept the
            // request either with or without it: LOAD"PROG" and LOAD"PROG.PRG" both
            // resolve to the host file "prog.prg".
            string want = name;
            if (want.EndsWith(".prg", StringComparison.OrdinalIgnoreCase))
            {
                want = want.Substring(0, want.Length - 4);
            }
            want = want.ToUpperInvariant();

            string[] files = System.IO.Directory.GetFiles(_path);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Length; i++)
            {
                ResolveEntry(files[i], out string cbmName, out _, out int dataOffset);
                if (!Matches(cbmName.ToUpperInvariant(), want))
                {
                    continue;
                }

                byte[] all = File.ReadAllBytes(files[i]);
                if (dataOffset <= 0)
                {
                    return all;
                }
                if (dataOffset >= all.Length)
                {
                    return Array.Empty<byte>();
                }

                // Strip the PC64 header — the remaining bytes are the raw CBM file
                // (for a PRG: 2-byte load address + program), exactly like a .prg.
                byte[] data = new byte[all.Length - dataOffset];
                Array.Copy(all, dataOffset, data, 0, data.Length);
                return data;
            }
            return null;
        }

        /// <inheritdoc/>
        public bool WriteFile(string name, byte[] fileData)
        {
            if (string.IsNullOrEmpty(name) || fileData == null)
            {
                return false;
            }
            if (!System.IO.Directory.Exists(_path))
            {
                return false;
            }

            // A folder-as-disk stores a CBM file as "<name>.prg" — the same convention
            // Directory()/ReadFile() round-trip (the .prg suffix is stripped for the
            // displayed name). The bytes are written verbatim (load-address header
            // included), so a subsequent ReadFile returns exactly what was saved.
            string hostName = ToHostFileName(name);
            if (hostName.Length == 0)
            {
                return false;
            }

            try
            {
                File.WriteAllBytes(Path.Combine(_path, hostName), fileData);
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

        // Turn a CBM file name into a safe host file name ending in ".prg". Any character
        // a host filename cannot carry is dropped; a name that already ends in .prg is not
        // doubled.
        private static string ToHostFileName(string cbmName)
        {
            string trimmed = cbmName.Trim();
            if (trimmed.EndsWith(".prg", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 4);
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            System.Text.StringBuilder sb = new System.Text.StringBuilder(trimmed.Length);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (c == invalid[j])
                    {
                        bad = true;
                        break;
                    }
                }
                if (!bad)
                {
                    sb.Append(c);
                }
            }

            string baseName = sb.ToString().Trim();
            return baseName.Length == 0 ? string.Empty : baseName + ".prg";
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
            string name = fileName;
            if (name.EndsWith(".prg", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - 4);
            }
            name = name.ToUpperInvariant();
            return name.Length > 16 ? name.Substring(0, 16) : name;
        }

        // CBM pattern: '*' matches the rest, '?' any single char.
        private static bool Matches(string name, string pattern)
        {
            for (int i = 0; i < pattern.Length; i++)
            {
                char pc = pattern[i];
                if (pc == '*')
                {
                    return true;
                }
                if (i >= name.Length)
                {
                    return false;
                }
                if (pc != '?' && pc != name[i])
                {
                    return false;
                }
            }
            return pattern.Length == name.Length;
        }
    }
}
