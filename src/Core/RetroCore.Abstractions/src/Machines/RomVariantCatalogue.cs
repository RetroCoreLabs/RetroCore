//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

using RetroCore.Abstractions.Paths;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Lists the versions of a ROM slot's chip that are on disk (the language versions of a
    /// character ROM, for example) and loads the one the user picked.
    /// </summary>
    /// <remarks>
    /// <para>The versions are found in the slot's ROM folders
    /// (<see cref="MachineRomAttribute.SearchFolders"/>), the same folders the ROM loader searches:</para>
    ///  - the slot's usual file (<see cref="MachineRomAttribute.Files"/>), as the value <see cref="DefaultChoice"/>; it is always listed, also when missing.
    ///  - every file of an accepted size whose SHA-1 is one of the machine's <see cref="MachineRomVariantAttribute"/> declarations, whatever its name; it gets that declaration's short name and plain name.
    ///  - every file named after the usual file with a name put in before the extension (<c>characters.swedish.bin</c> next to <c>characters.bin</c>) whose checksum the machine does not know; it is listed under the name from the file, marked as not known.
    /// <para>A file with the same contents as the usual file is not listed again. When two files
    /// give the same short name, the first one found wins (folder search order, then file name
    /// order). The usual file comes first, then the known versions in declaration order, then the
    /// others by name.</para>
    /// <para>Nothing here falls back quietly: <see cref="Find"/> throws with a plain message naming
    /// the file and the folders when the chosen version is not there.</para>
    /// </remarks>
    public static class RomVariantCatalogue
    {
        /// <summary>
        /// The short name of the slot's usual file, and the default of every ROM version option.
        /// </summary>
        public const string DefaultChoice = "default";

        /// <summary>
        /// The largest file read when a slot declares no sizes, so a big unrelated file in the ROM
        /// folder is not read just to be checked.
        /// </summary>
        private const long MaxUncheckedSize = 1024 * 1024;

        /// <summary>
        /// Lists the versions of a slot's chip present on disk.
        /// </summary>
        /// <param name="machineType">
        /// The machine class that declares the slot.
        /// </param>
        /// <param name="slot">
        /// The slot name.
        /// </param>
        /// <param name="machineHome">
        /// The machine's home folder, or null for the normal one
        /// (<see cref="RetroCorePaths.GetMachineHome(Type)"/>).
        /// </param>
        /// <returns>
        /// The versions, the usual file first; empty when the machine declares no such slot.
        /// </returns>
        public static IReadOnlyList<RomVariantChoice> FindPresent(Type machineType, string slot, string? machineHome = null)
        {
            return Scan(machineType, slot, machineHome, null);
        }

        /// <summary>
        /// Gives the version of a slot's chip with a short name, with its contents.
        /// </summary>
        /// <param name="machineType">
        /// The machine class that declares the slot.
        /// </param>
        /// <param name="slot">
        /// The slot name.
        /// </param>
        /// <param name="id">
        /// The short name picked (<c>default</c>, <c>norwegian</c>, ...); case does not matter.
        /// </param>
        /// <param name="machineHome">
        /// The machine's home folder, or null for the normal one.
        /// </param>
        /// <returns>
        /// The version, with a file and its contents.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the machine has no slot named <paramref name="slot"/>, or when no file holds
        /// the version <paramref name="id"/>. The message says which file was wanted, where it was
        /// looked for, and what to do.
        /// </exception>
        public static RomVariantChoice Find(Type machineType, string slot, string id, string? machineHome = null)
        {
            MachineRomAttribute? rom = MachineRomAttribute.Find(machineType, slot);
            if (rom == null)
            {
                throw new ArgumentException("The machine has no ROM slot named '" + slot + "'.", nameof(slot));
            }
            string wanted = (id ?? string.Empty).Trim();
            string home = machineHome ?? RetroCorePaths.GetMachineHome(machineType);
            List<string> problems = new List<string>();
            IReadOnlyList<RomVariantChoice> present = Scan(machineType, slot, home, problems);
            for (int i = 0; i < present.Count; i++)
            {
                if (string.Equals(present[i].Id, wanted, StringComparison.OrdinalIgnoreCase) && present[i].Path != null)
                {
                    return present[i];
                }
            }

            // Not there: say which file, where it was looked for, and what to do.
            string usual = rom.Files.Length > 0 ? rom.Files[0] : slot;
            string folders = string.Join("; ", MachineRomAttribute.SearchFolders(machineType, home, rom.MediaType));
            StringBuilder message = new StringBuilder();
            if (string.Equals(wanted, DefaultChoice, StringComparison.OrdinalIgnoreCase))
            {
                message.Append("The usual ROM file for '").Append(slot).Append("' (").Append(string.Join(" or ", rom.Files))
                    .Append(") is not in the ROM folder. Looked in: ").Append(folders).Append('.');
            }
            else
            {
                MachineRomVariantAttribute? known = FindKnownById(machineType, slot, wanted);
                message.Append("The ROM chosen for '").Append(slot).Append("', ");
                message.Append(known != null && known.Label.Length > 0 ? known.Label + " (" + wanted + ")" : "'" + wanted + "'");
                message.Append(", is not in the ROM folder. Looked in: ").Append(folders).Append(". Put the ROM there as ")
                    .Append(VariantFileName(usual, wanted));
                if (known != null && known.Sha1.Length > 0)
                {
                    message.Append(" (SHA-1 ").Append(known.Sha1).Append(')');
                }
                message.Append(", or choose another one in the machine's settings.");
            }
            if (problems.Count > 0)
            {
                message.Append(" Files that could not be read: ").Append(string.Join("; ", problems)).Append('.');
            }
            throw new ArgumentException(message.ToString(), nameof(id));
        }

        /// <summary>
        /// Gives the file name a version of a slot's chip is saved under: the usual file's name with
        /// the short name put in before the extension.
        /// </summary>
        /// <param name="usualFile">
        /// The slot's usual file name, for example <c>characters.bin</c>.
        /// </param>
        /// <param name="id">
        /// The version's short name, for example <c>norwegian</c>.
        /// </param>
        /// <returns>
        /// The file name, for example <c>characters.norwegian.bin</c>.
        /// </returns>
        public static string VariantFileName(string usualFile, string id)
        {
            string ext = Path.GetExtension(usualFile);
            string stem = Path.GetFileNameWithoutExtension(usualFile);
            return stem + "." + id + ext;
        }

        /// <summary>
        /// Describes, for help text, the values a ROM version option takes.
        /// </summary>
        /// <param name="machineType">
        /// The machine class that declares the slot.
        /// </param>
        /// <param name="slot">
        /// The slot name.
        /// </param>
        /// <returns>
        /// For example <c>default|standard|norwegian|NAME (for a file characters.NAME.bin)</c>.
        /// </returns>
        public static string DescribeValues(Type machineType, string slot)
        {
            MachineRomAttribute? rom = MachineRomAttribute.Find(machineType, slot);
            StringBuilder sb = new StringBuilder(DefaultChoice);
            MachineRomVariantAttribute[] known = KnownVariants(machineType, slot);
            for (int i = 0; i < known.Length; i++)
            {
                sb.Append('|').Append(known[i].Id);
            }
            if (rom != null && rom.Files.Length > 0)
            {
                sb.Append("|NAME (for a file ").Append(VariantFileName(rom.Files[0], "NAME")).Append(')');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Gives the known versions a machine declares for a slot, in declaration order.
        /// </summary>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="slot">
        /// The slot name; case does not matter.
        /// </param>
        /// <returns>
        /// The declarations; empty when there are none.
        /// </returns>
        public static MachineRomVariantAttribute[] KnownVariants(Type machineType, string slot)
        {
            if (machineType == null)
            {
                return Array.Empty<MachineRomVariantAttribute>();
            }
            object[] attrs = machineType.GetCustomAttributes(typeof(MachineRomVariantAttribute), inherit: false);
            List<MachineRomVariantAttribute> result = new List<MachineRomVariantAttribute>(attrs.Length);
            for (int i = 0; i < attrs.Length; i++)
            {
                if (attrs[i] is MachineRomVariantAttribute v && string.Equals(v.Slot, slot, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(v);
                }
            }
            return result.ToArray();
        }

        /// <summary>
        /// Computes the SHA-1 of a ROM image.
        /// </summary>
        /// <param name="data">
        /// The bytes; null counts as empty.
        /// </param>
        /// <returns>
        /// 40 lower case hex digits, or an empty string on a platform with no SHA-1 (then no file
        /// can be recognised by its checksum, and only the file name rule applies).
        /// </returns>
        public static string ComputeSha1(byte[]? data)
        {
            byte[] hash;
            try
            {
                hash = SHA1.HashData(data ?? Array.Empty<byte>());
            }
            catch (PlatformNotSupportedException)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        // The list, with the files that could not be read added to problems when it is given.
        private static IReadOnlyList<RomVariantChoice> Scan(Type machineType, string slot, string? machineHome, List<string>? problems)
        {
            MachineRomAttribute? rom = MachineRomAttribute.Find(machineType, slot);
            if (rom == null)
            {
                return Array.Empty<RomVariantChoice>();
            }
            string home = machineHome ?? RetroCorePaths.GetMachineHome(machineType);
            List<string> folders = MachineRomAttribute.SearchFolders(machineType, home, rom.MediaType);
            MachineRomVariantAttribute[] known = KnownVariants(machineType, slot);

            // ── The usual file: the first of the slot's names, folder by folder, of an accepted size
            // (the order the ROM loader uses). ──
            string? usualPath = null;
            byte[] usualData = Array.Empty<byte>();
            for (int d = 0; d < folders.Count && usualPath == null; d++)
            {
                for (int f = 0; f < rom.Files.Length && usualPath == null; f++)
                {
                    string candidate = Path.Combine(folders[d], rom.Files[f]);
                    if (!File.Exists(candidate))
                    {
                        continue;
                    }
                    byte[]? data = TryRead(candidate, problems);
                    if (data != null && SizeAccepted(rom, data.Length))
                    {
                        usualPath = candidate;
                        usualData = data;
                    }
                }
            }
            string usualSha1 = usualPath != null ? ComputeSha1(usualData) : string.Empty;
            int usualKnown = usualPath != null ? IndexOfSha1(known, usualSha1) : -1;
            string usualName = rom.Files.Length > 0 ? rom.Files[0] : slot;
            string usualLabel;
            string usualDescription;
            if (usualPath == null)
            {
                usualLabel = "Usual file (missing)";
                usualDescription = "The usual file, " + string.Join(" or ", rom.Files) + ", is not in the ROM folder.";
            }
            else if (usualKnown >= 0)
            {
                usualLabel = LabelOf(known[usualKnown]);
                usualDescription = "The usual file, " + Path.GetFileName(usualPath) + ".";
            }
            else
            {
                usualLabel = "Usual file (not a version this machine knows)";
                usualDescription = "The usual file, " + Path.GetFileName(usualPath) + ". Its checksum is not one this machine knows.";
            }
            RomVariantChoice usual = new RomVariantChoice(DefaultChoice, usualLabel, usualDescription, usualPath, usualSha1, usualData,
                usualKnown >= 0, isUsualFile: true);

            // ── Every other file: known by checksum, or named by the file name rule. ──
            RomVariantChoice?[] knownFound = new RomVariantChoice?[known.Length];
            List<RomVariantChoice> others = new List<RomVariantChoice>();
            for (int d = 0; d < folders.Count; d++)
            {
                if (!Directory.Exists(folders[d]))
                {
                    continue;
                }
                string[] files;
                try
                {
                    files = Directory.GetFiles(folders[d]);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    problems?.Add(folders[d] + ": " + ex.Message);
                    continue;
                }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int f = 0; f < files.Length; f++)
                {
                    string path = files[f];
                    string name = Path.GetFileName(path);
                    if (string.Equals(path, usualPath, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    long length;
                    try
                    {
                        length = new FileInfo(path).Length;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        problems?.Add(name + ": " + ex.Message);
                        continue;
                    }
                    if (rom.Sizes.Length > 0 ? !SizeAccepted(rom, length) : length > MaxUncheckedSize)
                    {
                        continue;
                    }

                    // Only files that could be a version are read: a known size, or a name that
                    // follows the rule.
                    // A file with another of the slot's usual names is offered only when its checksum
                    // is a known version's: a free replacement beside the original, say.
                    string? namedId = rom.Files.Length > 0 && !IsUsualName(rom, name) ? IdFromFileName(rom.Files[0], name) : null;
                    if (rom.Sizes.Length == 0 && namedId == null && known.Length == 0)
                    {
                        continue;
                    }
                    byte[]? data = TryRead(path, problems);
                    if (data == null)
                    {
                        continue;
                    }
                    string sha1 = ComputeSha1(data);
                    if (usualPath != null && sha1.Length > 0 && string.Equals(sha1, usualSha1, StringComparison.Ordinal))
                    {
                        // The same ROM as the usual file; listing it twice would offer no choice.
                        continue;
                    }
                    int k = IndexOfSha1(known, sha1);
                    if (k >= 0)
                    {
                        if (knownFound[k] == null)
                        {
                            string description = known[k].Description.Length > 0
                                ? known[k].Description + " File " + name + "."
                                : "File " + name + ".";
                            knownFound[k] = new RomVariantChoice(known[k].Id, LabelOf(known[k]), description, path, sha1, data, true, false);
                        }
                        continue;
                    }
                    if (namedId != null)
                    {
                        others.Add(new RomVariantChoice(namedId, namedId + " (not a version this machine knows)",
                            "File " + name + ". Its checksum is not one this machine knows.", path, sha1, data, false, false));
                    }
                }
            }

            // ── Usual file first, then the known versions in declaration order, then the rest by name. ──
            List<RomVariantChoice> result = new List<RomVariantChoice>(1 + knownFound.Length + others.Count);
            result.Add(usual);
            for (int k = 0; k < knownFound.Length; k++)
            {
                RomVariantChoice? found = knownFound[k];
                if (found != null && !ContainsId(result, found.Id))
                {
                    result.Add(found);
                }
            }
            for (int i = 0; i < others.Count; i++)
            {
                if (!ContainsId(result, others[i].Id))
                {
                    result.Add(others[i]);
                }
            }
            return result;
        }

        // The known version with a short name, or null.
        private static MachineRomVariantAttribute? FindKnownById(Type machineType, string slot, string id)
        {
            MachineRomVariantAttribute[] known = KnownVariants(machineType, slot);
            for (int i = 0; i < known.Length; i++)
            {
                if (string.Equals(known[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return known[i];
                }
            }
            return null;
        }

        // The short name in a file name that follows the rule (characters.NAME.bin for
        // characters.bin), lower case; null when the name does not follow it or the name part holds
        // anything but letters, digits, hyphens and underscores.
        private static string? IdFromFileName(string usualFile, string fileName)
        {
            string ext = Path.GetExtension(usualFile);
            string prefix = Path.GetFileNameWithoutExtension(usualFile) + ".";
            if (fileName.Length <= prefix.Length + ext.Length
                || !fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || !fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            string middle = fileName.Substring(prefix.Length, fileName.Length - prefix.Length - ext.Length);
            for (int i = 0; i < middle.Length; i++)
            {
                char c = middle[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                if (!ok)
                {
                    return null;
                }
            }
            return middle.ToLowerInvariant();
        }

        // Reads a file; a file that cannot be read is added to problems and gives null.
        private static byte[]? TryRead(string path, List<string>? problems)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                problems?.Add(Path.GetFileName(path) + ": " + ex.Message);
                return null;
            }
        }

        private static bool IsUsualName(MachineRomAttribute rom, string name)
        {
            for (int i = 0; i < rom.Files.Length; i++)
            {
                if (string.Equals(rom.Files[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool SizeAccepted(MachineRomAttribute rom, long length)
        {
            if (rom.Sizes.Length == 0)
            {
                return true;
            }
            for (int i = 0; i < rom.Sizes.Length; i++)
            {
                if (rom.Sizes[i] == length)
                {
                    return true;
                }
            }
            return false;
        }

        private static int IndexOfSha1(MachineRomVariantAttribute[] known, string sha1)
        {
            if (sha1.Length == 0)
            {
                return -1;
            }
            for (int i = 0; i < known.Length; i++)
            {
                if (string.Equals(known[i].Sha1, sha1, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        private static string LabelOf(MachineRomVariantAttribute variant)
        {
            return variant.Label.Length > 0 ? variant.Label : variant.Id;
        }

        private static bool ContainsId(List<RomVariantChoice> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
