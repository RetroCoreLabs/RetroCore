//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


using System;
using System.IO;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// What the host says about the file a disk image is kept in. One place for all
    /// machines and disk image classes, so every image is judged alike.
    /// </summary>
    public static class HostImageFile
    {
        /// <summary>
        /// Whether a disk image's file cannot be written: it is there and marked read-only, or
        /// the host refuses to tell. A drive treats such a disk as write protected; a write
        /// would stay in memory and be lost.
        /// </summary>
        /// <param name="path">The file the image is kept in, or <c>null</c> or empty for an image in memory only.</param>
        /// <returns><c>true</c> when the file cannot be written; <c>false</c> for an image without a file.</returns>
        public static bool IsMarkedReadOnly(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            try
            {
                FileInfo file = new FileInfo(path);
                return file.Exists && file.IsReadOnly;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }
    }
}
