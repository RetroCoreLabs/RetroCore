//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Security.Cryptography;

using RetroCore.Abstractions.Media;

namespace RetroCore.Media.Catalogue.Providers
{
    /// <summary>
    /// The download step every provider shares: fetch into a side file, check it, then give it its real name.
    /// </summary>
    internal static class ProviderDownload
    {
        private const int CopyBufferBytes = 64 * 1024;

        private const string PartialSuffix = ".part";

        /// <summary>
        /// Downloads <paramref name="file"/> to <paramref name="destinationPath"/>.
        /// </summary>
        /// <remarks>
        /// The bytes go to the destination path plus <c>.part</c> first, so a half-finished download never
        /// looks like a complete image. When the site gave an md5 the side file is hashed before it
        /// is renamed; on a mismatch it is deleted and the call throws, so a damaged copy can never
        /// be mounted or later taken for a finished download by the size check.
        /// </remarks>
        /// <param name="transport">The HTTP seam.</param>
        /// <param name="file">The file to fetch.</param>
        /// <param name="destinationPath">The final local path; its folder is created when missing.</param>
        /// <param name="progress">Where to report progress, or null.</param>
        /// <exception cref="InvalidDataException">The downloaded bytes do not match the md5 the site gave.</exception>
        internal static void ToFile(IMediaCatalogueTransport transport, MediaCatalogueFile file, string destinationPath, MediaCatalogueProgress? progress)
        {
            string? folder = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            string partial = destinationPath + PartialSuffix;
            using (FileStream output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferBytes))
            {
                transport.GetToStream(file.DownloadUrl, output, progress);
            }

            if (!string.IsNullOrEmpty(file.Md5))
            {
                string actual = Md5Of(partial);
                if (!string.Equals(actual, file.Md5, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(partial);
                    throw new InvalidDataException("Download of " + file.FileName + " is damaged: the site says md5 "
                        + file.Md5 + ", the bytes received hash to " + actual + ". The partial file was deleted.");
                }
            }

            if (File.Exists(destinationPath))
            {
                File.Delete(destinationPath);
            }
            File.Move(partial, destinationPath);
        }

        /// <summary>
        /// The md5 of a file as lowercase hex, the form the Internet Archive metadata uses.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <returns>32 lowercase hex digits.</returns>
        internal static string Md5Of(string path)
        {
            using FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferBytes);
            byte[] hash = MD5.HashData(input);
            return Convert.ToHexStringLower(hash);
        }
    }
}
