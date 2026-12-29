//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;

namespace RetroCore.Common
{
    /// <summary>
    /// Writes a file so that it is always whole: the old contents or the new ones, never a part.
    /// </summary>
    /// <remarks>
    /// The new contents go into a second file in the same folder, which then takes the file's name in
    /// one step (<see cref="File.Move(string, string, bool)"/>, and on Windows <see cref="File.Replace(string, string, string?)"/>
    /// for a file that is there already). A program killed half way leaves the
    /// old file as it was, and at worst one extra file ending in <see cref="PartEnding"/>.
    /// </remarks>
    public static class WholeFile
    {
        /// <summary>What the name of a file not yet complete ends in. Never part of the data.</summary>
        public const string PartEnding = ".part";

        // Windows error codes, the low half of IOException.HResult: another program has the file open.
        private const int SharingViolation = 32;
        private const int LockViolation = 33;

        // The virus scanner holds a file for a moment after it was written.
        private const int RetryMilliseconds = 20;
        private const int GiveUpMilliseconds = 2000;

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
                PutInPlace(part, path);
            }
            catch
            {
                // Deleting a file that is not there is no error.
                File.Delete(part);
                throw;
            }
        }

        // Gives the new file the old one's name; waits a short while for a program that has the old one open.
        private static void PutInPlace(string part, string path)
        {
            long start = Environment.TickCount64;
            while (true)
            {
                try
                {
                    MoveOver(part, path);
                    return;
                }
                catch (IOException ex) when (OperatingSystem.IsWindows()
                    && (ex.HResult & 0xFFFF) is (SharingViolation or LockViolation)
                    && Environment.TickCount64 - start < GiveUpMilliseconds)
                {
                    Thread.Sleep(RetryMilliseconds);
                }
            }
        }

        // Windows refuses to move a file over one that is open, also when it was opened with
        // FileShare.Delete ("access denied"). Its call for replacing a file allows that: the program
        // that has the old file open goes on reading the old contents.
        private static void MoveOver(string part, string path)
        {
            if (OperatingSystem.IsWindows() && File.Exists(path))
            {
                try
                {
                    File.Replace(part, path, null);
                    return;
                }
                catch (FileNotFoundException) when (!File.Exists(path))
                {
                    // Deleted by another program since the look above: there is nothing to replace.
                }
            }
            File.Move(part, path, overwrite: true);
        }
    }
}
