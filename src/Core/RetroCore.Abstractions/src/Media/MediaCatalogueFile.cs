//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Media
{
    /// <summary>
    /// One downloadable file that belongs to a release: a tape or disk image, a zip holding
    /// images, or a picture (cover scan, inlay, screenshot).
    /// </summary>
    public sealed class MediaCatalogueFile
    {
        /// <summary>
        /// Creates a file entry.
        /// </summary>
        /// <param name="siteId">The id of the site provider that listed it.</param>
        /// <param name="path">The site-relative path of the file.</param>
        /// <param name="fileName">The file name without any folder.</param>
        /// <param name="sizeBytes">The size in bytes, or -1 when the site does not say.</param>
        /// <param name="md5">The MD5 as lowercase hex, or null when the site does not give one.</param>
        /// <param name="downloadUrl">The absolute URL that returns the file bytes.</param>
        public MediaCatalogueFile(string siteId, string path, string fileName, long sizeBytes, string? md5, string downloadUrl)
        {
            SiteId = siteId ?? throw new ArgumentNullException(nameof(siteId));
            Path = path ?? throw new ArgumentNullException(nameof(path));
            FileName = fileName ?? throw new ArgumentNullException(nameof(fileName));
            SizeBytes = sizeBytes;
            Md5 = md5;
            DownloadUrl = downloadUrl ?? throw new ArgumentNullException(nameof(downloadUrl));
            Extension = ExtensionOf(fileName);
        }

        /// <summary>
        /// The id of the site provider that listed this file.
        /// </summary>
        public string SiteId { get; }

        /// <summary>
        /// The site-relative path of the file.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// The file name without any folder.
        /// </summary>
        public string FileName { get; }

        /// <summary>
        /// The extension in lowercase without the dot, or empty when the name has none.
        /// </summary>
        public string Extension { get; }

        /// <summary>
        /// The size in bytes, or -1 when the site does not say.
        /// </summary>
        public long SizeBytes { get; }

        /// <summary>
        /// The MD5 as lowercase hex, or null when the site does not give one.
        /// </summary>
        public string? Md5 { get; }

        /// <summary>
        /// The absolute URL that returns the file bytes.
        /// </summary>
        public string DownloadUrl { get; }

        /// <summary>
        /// True when the extension is a picture format the archives use for covers and screenshots.
        /// </summary>
        public bool IsPicture => Extension == "jpg" || Extension == "jpeg" || Extension == "png" || Extension == "gif";

        /// <summary>
        /// True when the file is a zip that may hold the images.
        /// </summary>
        public bool IsZip => Extension == "zip";

        /// <summary>
        /// Returns the lowercase extension of a file name without the dot.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <returns>The extension, or empty when there is none.</returns>
        public static string ExtensionOf(string fileName)
        {
            int dot = fileName.LastIndexOf('.');
            if (dot < 0 || dot == fileName.Length - 1)
            {
                return string.Empty;
            }
            return fileName.Substring(dot + 1).ToLowerInvariant();
        }
    }
}
