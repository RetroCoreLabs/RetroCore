//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Fetches the free ROM files a machine names with <see cref="MachineFreeRomAttribute"/>, checks
    /// them and puts them in the machine's ROM folder.
    /// </summary>
    /// <remarks>
    /// Every front end uses this one: the buttons of the window program and the command
    /// <c>machine.rom.download</c>. A file whose bytes are not the expected ones is never stored, and
    /// a file of the user is never overwritten.
    /// </remarks>
    public sealed class FreeRomDownloader
    {
        private readonly IMediaCatalogueTransport _transport;

        /// <summary>
        /// Creates a downloader.
        /// </summary>
        /// <param name="transport">
        /// What fetches the files; tests pass a fake.
        /// </param>
        public FreeRomDownloader(IMediaCatalogueTransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// Fetches files for a machine and makes the machine use them from its next start.
        /// </summary>
        /// <remarks>
        /// A slot finds its file by name. Where another file in the folder comes first, the slot is
        /// set to the fetched file in <c>roms.override.json</c>, as the ROM window does, so that what
        /// the user asked for is what the machine uses. All files are fetched and checked before the
        /// first one is stored.
        /// </remarks>
        /// <param name="machineType">
        /// The machine class.
        /// </param>
        /// <param name="files">
        /// The files to fetch.
        /// </param>
        /// <param name="progress">
        /// Where to report the bytes fetched, or null.
        /// </param>
        /// <param name="machineHome">
        /// The machine's home folder; null for the usual one.
        /// </param>
        /// <returns>
        /// The full path of each file, in the order of <paramref name="files"/>.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when what came back is not the expected file.
        /// </exception>
        /// <exception cref="IOException">
        /// Thrown when the file cannot be stored, or another file with its name is in the folder.
        /// </exception>
        public IReadOnlyList<string> Download(
            Type machineType,
            IReadOnlyList<MachineFreeRomAttribute> files,
            MediaCatalogueProgress? progress = null,
            string? machineHome = null)
        {
            ArgumentNullException.ThrowIfNull(machineType);
            ArgumentNullException.ThrowIfNull(files);
            string home = machineHome ?? RetroCorePaths.GetMachineHome(machineType);

            byte[]?[] contents = new byte[files.Count][];
            string[] paths = new string[files.Count];
            for (int i = 0; i < files.Count; i++)
            {
                paths[i] = PathFor(machineType, files[i], home);
                if (File.Exists(paths[i]))
                {
                    if (!IsExpected(files[i], File.ReadAllBytes(paths[i])))
                    {
                        throw new IOException("Another file named " + files[i].FileName + " is in the folder already, and it is not "
                            + files[i].Name + ". Move or rename it first: " + paths[i]);
                    }
                    continue;
                }
                contents[i] = Fetch(files[i], progress);
            }

            for (int i = 0; i < files.Count; i++)
            {
                if (contents[i] is byte[] data) Store(paths[i], data);
            }
            UseFiles(machineType, home, files, paths);
            return paths;
        }

        private static string PathFor(Type machineType, MachineFreeRomAttribute file, string home)
        {
            MachineRomAttribute slot = MachineRomAttribute.Find(machineType, file.Slot)
                ?? throw new InvalidOperationException(machineType.Name + " has no ROM slot named '" + file.Slot + "'.");
            return Path.Combine(MachineRomAttribute.SearchFolders(machineType, home, slot.MediaType)[0], file.FileName);
        }

        private byte[] Fetch(MachineFreeRomAttribute file, MediaCatalogueProgress? progress)
        {
            using MemoryStream body = new MemoryStream();
            _transport.GetToStream(file.Url, body, progress);
            byte[] data = file.ArchiveMember.Length == 0 ? body.ToArray() : ReadMember(file, body);
            if (!IsExpected(file, data))
            {
                throw new InvalidDataException("The file from " + file.Url + " is not the " + file.Name
                    + " this machine was tested with (its checksum is another), so it was not stored.");
            }
            return data;
        }

        private static byte[] ReadMember(MachineFreeRomAttribute file, MemoryStream body)
        {
            body.Position = 0;
            using ZipArchive zip = new ZipArchive(body, ZipArchiveMode.Read, leaveOpen: true);
            ZipArchiveEntry? entry = zip.GetEntry(file.ArchiveMember);
            if (entry == null || entry.Length != file.Size)
            {
                throw new InvalidDataException("The zip file from " + file.Url + " does not hold " + file.ArchiveMember
                    + " in the expected size, so nothing was stored.");
            }
            byte[] data = new byte[file.Size];
            using Stream member = entry.Open();
            member.ReadExactly(data);
            return data;
        }

        private static bool IsExpected(MachineFreeRomAttribute file, byte[] data)
        {
            return data.Length == file.Size
                && string.Equals(Convert.ToHexStringLower(SHA256.HashData(data)), file.Sha256, StringComparison.Ordinal);
        }

        // Written beside the final name first, so a full disk never leaves half a ROM under it.
        private static void Store(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string part = path + ".part";
            try
            {
                File.WriteAllBytes(part, data);
                File.Move(part, path, overwrite: false);
            }
            finally
            {
                File.Delete(part);
            }
        }

        private static void UseFiles(Type machineType, string home, IReadOnlyList<MachineFreeRomAttribute> files, string[] paths)
        {
            IReadOnlyList<RomSlotResult> now = RomManager.Resolve(machineType, null, home);
            Dictionary<string, string>? overrides = null;
            for (int i = 0; i < files.Count; i++)
            {
                for (int s = 0; s < now.Count; s++)
                {
                    if (!string.Equals(now[s].Slot, files[i].Slot, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(now[s].ResolvedPath, paths[i], StringComparison.OrdinalIgnoreCase)) continue;
                    overrides ??= RomManager.LoadOverrides(machineType, home);
                    overrides[files[i].Slot] = paths[i];
                }
            }
            if (overrides != null) RomManager.SaveModelOverrides(machineType, home, overrides);
        }
    }
}
