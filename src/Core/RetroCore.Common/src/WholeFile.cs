//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Common
{
    /// <summary>
    /// Writes a file so that it is always whole: the old contents or the new ones, never a part.
    /// </summary>
    /// <remarks>
    /// The new contents go into a second file in the same folder, which then takes the file's name in
    /// one step (<see cref="File.Move(string, string, bool)"/>). A program killed half way leaves the
    /// old file as it was, and at worst one extra file ending in <see cref="PartEnding"/>.
    /// </remarks>
    public static class WholeFile
    {
        /// <summary>What the name of a file not yet complete ends in. Never part of the data.</summary>
        public const string PartEnding = ".part";

        /// <summary>
        /// Writes a file, replacing the one there.
        /// </summary>
        /// <param name="path">The file. Its folder must exist.</param>
        /// <param name="contents">The new contents.</param>
        /// <exception cref="IOException">The file could not be written; the old one is unchanged.</exception>
        /// <exception cref="UnauthorizedAccessException">No permission; the old file is unchanged.</exception>
        public static void Write(string path, byte[] contents)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (contents == null) throw new ArgumentNullException(nameof(contents));
            // A name of its own for every write: two programs may write the same file at the same
            // time, and one must not move the other's half-written file into place.
            string part = path + "." + Guid.NewGuid().ToString("N") + PartEnding;
            try
            {
                File.WriteAllBytes(part, contents);
                File.Move(part, path, overwrite: true);
            }
            catch
            {
                // Deleting a file that is not there is no error.
                File.Delete(part);
                throw;
            }
        }
    }
}
