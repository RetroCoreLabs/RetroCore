//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Lists and unpacks the members of a downloaded zip, or the one file inside a gzip. The World
    /// of Dragon CoCo tree and the Internet Archive both hand out zips with the disk image inside.
    /// </summary>
    /// <remarks>
    /// A gzip (<c>.gz</c>) holds exactly one file and no name list, so its member is the file's own
    /// name without the <c>.gz</c>: <c>Game.d64.gz</c> holds <c>Game.d64</c>. That is how the
    /// zimmers C64 tree and its mirrors, and the NetBSD Sun-2 disk image, are packed.
    /// A tar inside a gzip (<c>.tar.gz</c>, <c>.tgz</c>) is not unpacked: its member would be a
    /// tar, and no machine takes a tar.
    /// </remarks>
    public static class MediaArchiveExtractor
    {
        /// <summary>
        /// The extension of a zip, without the dot.
        /// </summary>
        public const string ZipExtension = "zip";

        /// <summary>
        /// The extension of a gzip, without the dot.
        /// </summary>
        public const string GzipExtension = "gz";

        /// <summary>
        /// True when the file is a zip or a gzip, so its mountable files are inside it.
        /// </summary>
        /// <param name="path">
        /// The file name or path.
        /// </param>
        /// <returns>
        /// True for <c>.zip</c> and <c>.gz</c>.
        /// </returns>
        public static bool IsArchive(string path)
        {
            string ext = MediaCatalogueFile.ExtensionOf(path);
            return ext == ZipExtension || ext == GzipExtension;
        }

        /// <summary>
        /// The extension that says what the file is as media: its own extension, or for a gzip the
        /// extension of the file inside it.
        /// </summary>
        /// <param name="name">
        /// The file name, without any folder.
        /// </param>
        /// <returns>
        /// The lowercase extension without the dot (<c>d64</c> for both <c>Game.d64</c> and
        /// <c>Game.d64.gz</c>), or empty when there is none.
        /// </returns>
        public static string MediaExtensionOf(string name)
        {
            string ext = MediaCatalogueFile.ExtensionOf(name);
            if (ext != GzipExtension)
            {
                return ext;
            }
            return MediaCatalogueFile.ExtensionOf(GzipMemberName(name));
        }

        /// <summary>
        /// The name of the one file a gzip holds: its own name without the <c>.gz</c>.
        /// </summary>
        /// <param name="gzipName">
        /// The gzip's file name or path.
        /// </param>
        /// <returns>
        /// The member name, without any folder.
        /// </returns>
        public static string GzipMemberName(string gzipName)
        {
            string name = Path.GetFileName(gzipName);
            return name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 3) : name;
        }

        /// <summary>
        /// Lists the member paths of a zip, or the one member of a gzip, whose extension is one of
        /// the wanted set.
        /// </summary>
        /// <param name="zipPath">The zip or gzip on disk.</param>
        /// <param name="wantedExtensions">Lowercase extensions without the dot; empty means every member.</param>
        /// <returns>The member paths inside the archive, in archive order.</returns>
        public static string[] ListMembers(string zipPath, string[] wantedExtensions)
        {
            if (MediaCatalogueFile.ExtensionOf(zipPath) == GzipExtension)
            {
                string member = GzipMemberName(zipPath);
                return wantedExtensions.Length == 0 || HasWantedExtension(member, wantedExtensions) ? new[] { member } : Array.Empty<string>();
            }
            List<string> names = new List<string>();
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                for (int i = 0; i < zip.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = zip.Entries[i];
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.Length == 0)
                    {
                        continue;
                    }
                    if (wantedExtensions.Length == 0 || HasWantedExtension(entry.FullName, wantedExtensions))
                    {
                        names.Add(entry.FullName);
                    }
                }
            }
            return names.ToArray();
        }

        /// <summary>
        /// Unpacks every wanted member into a folder named after the zip, beside it; a gzip's one
        /// file is unpacked beside the gzip itself. Members that are already there with the same
        /// size are not written again.
        /// </summary>
        /// <param name="zipPath">The zip or gzip on disk.</param>
        /// <param name="wantedExtensions">Lowercase extensions without the dot; empty means every member.</param>
        /// <returns>The local paths of the unpacked members, in archive order.</returns>
        public static string[] Extract(string zipPath, string[] wantedExtensions)
        {
            if (MediaCatalogueFile.ExtensionOf(zipPath) == GzipExtension)
            {
                return ExtractGzip(zipPath, wantedExtensions);
            }
            string targetFolder = ExtractFolderFor(zipPath);
            Directory.CreateDirectory(targetFolder);
            List<string> paths = new List<string>();
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                for (int i = 0; i < zip.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = zip.Entries[i];
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.Length == 0)
                    {
                        continue;
                    }
                    if (wantedExtensions.Length > 0 && !HasWantedExtension(entry.FullName, wantedExtensions))
                    {
                        continue;
                    }
                    // Flatten: only the member's own name is kept, so a zip with one nested folder
                    // still lands as <zipname>/<image>. Two members with the same name in different
                    // folders would collide; the archives seen so far do not do that.
                    string name = Path.GetFileName(entry.FullName);
                    string destination = Path.Combine(targetFolder, name);
                    FileInfo existing = new FileInfo(destination);
                    if (!existing.Exists || existing.Length != entry.Length)
                    {
                        entry.ExtractToFile(destination, overwrite: true);
                    }
                    paths.Add(destination);
                }
            }
            return paths.ToArray();
        }

        /// <summary>
        /// The folder a zip is unpacked into: beside the zip, named after it without the extension.
        /// </summary>
        /// <param name="zipPath">The zip on disk.</param>
        /// <returns>The folder path.</returns>
        public static string ExtractFolderFor(string zipPath)
        {
            string? dir = Path.GetDirectoryName(zipPath);
            string stem = Path.GetFileNameWithoutExtension(zipPath);
            return string.IsNullOrEmpty(dir) ? stem : Path.Combine(dir, stem);
        }

        // A gzip names no member, so the file inside lands beside the gzip under the gzip's own name
        // without ".gz". Unpacked first to a ".part" file and renamed when complete, so a crash in
        // the middle never leaves a short image that looks finished. The gzip trailer's size field
        // is the length modulo 4 GiB; a file already there with that length is taken as done.
        private static string[] ExtractGzip(string gzipPath, string[] wantedExtensions)
        {
            string member = GzipMemberName(gzipPath);
            if (wantedExtensions.Length > 0 && !HasWantedExtension(member, wantedExtensions))
            {
                return Array.Empty<string>();
            }
            string? dir = Path.GetDirectoryName(gzipPath);
            string destination = string.IsNullOrEmpty(dir) ? member : Path.Combine(dir, member);
            FileInfo existing = new FileInfo(destination);
            if (existing.Exists && (uint)existing.Length == GzipTrailerSize(gzipPath))
            {
                return new[] { destination };
            }
            string part = destination + ".part";
            using (FileStream input = File.OpenRead(gzipPath))
            using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
            using (FileStream output = File.Create(part))
            {
                // GZipStream also reads several gzip members laid end to end, as gzip itself does.
                gzip.CopyTo(output);
            }
            File.Move(part, destination, overwrite: true);
            return new[] { destination };
        }

        // The last four bytes of a gzip: the unpacked length modulo 4 GiB, little endian
        // (RFC 1952, section 2.3.1, ISIZE).
        private static uint GzipTrailerSize(string gzipPath)
        {
            using (FileStream input = File.OpenRead(gzipPath))
            {
                if (input.Length < 4)
                {
                    return 0;
                }
                input.Seek(-4, SeekOrigin.End);
                Span<byte> size = stackalloc byte[4];
                input.ReadExactly(size);
                return BinaryPrimitives.ReadUInt32LittleEndian(size);
            }
        }

        private static bool HasWantedExtension(string memberName, string[] wantedExtensions)
        {
            int dot = memberName.LastIndexOf('.');
            if (dot < 0)
            {
                return false;
            }
            string ext = memberName.Substring(dot + 1).ToLowerInvariant();
            for (int i = 0; i < wantedExtensions.Length; i++)
            {
                if (wantedExtensions[i] == ext)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
