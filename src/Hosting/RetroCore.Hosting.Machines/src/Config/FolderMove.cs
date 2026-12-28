//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;

using RetroCore.Abstractions.Storage;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Moves (renames) a folder, waiting a moment when Windows still holds a file in it.
    /// </summary>
    /// <remarks>
    /// A folder full of files that were just written (an unpacked import) is often held for a
    /// moment by the virus scanner or the search indexer, and Windows then refuses to move it:
    /// "Access to the path ... is denied" or a sharing violation. Measured 2026-12-10: the
    /// MachineArchiveTests import test failed that way about once in fifteen runs. The move is
    /// tried again every <see cref="RetryMs"/> ms for up to <see cref="WaitMs"/> ms; after that
    /// the original error goes on unchanged.
    /// </remarks>
    public static class FolderMove
    {
        // ── Constants ──

        /// <summary>
        /// Time between two tries, in milliseconds.
        /// </summary>
        public const int RetryMs = 20;

        /// <summary>
        /// How long to keep trying, in milliseconds.
        /// </summary>
        public const int WaitMs = 2000;

        // ── Public methods ──

        /// <summary>
        /// Moves the folder <paramref name="from"/> to <paramref name="to"/>, trying again while a
        /// file in it is held.
        /// </summary>
        /// <param name="from">
        /// The folder to move.
        /// </param>
        /// <param name="to">
        /// Its new path; must not exist.
        /// </param>
        /// <exception cref="IOException">
        /// The move failed for another reason, or the file was still held after the wait.
        /// </exception>
        /// <exception cref="UnauthorizedAccessException">
        /// The folder may not be moved at all (rights).
        /// </exception>
        public static void Move(string from, string to)
        {
            long deadline = Environment.TickCount64 + WaitMs;
            while (true)
            {
                try
                {
                    Directory.Move(from, to);
                    return;
                }
                catch (IOException ex) when (IsHeld(ex) && Environment.TickCount64 < deadline)
                {
                    Thread.Sleep(RetryMs);
                }
            }
        }

        // ── Private methods ──

        // On Windows also access denied (5): Directory.Move reports a held file inside the folder this
        // way, as an IOException, measured 2026-12-10 by FolderMoveTests. Linux moves a folder with a
        // held file in it without an error (measured 2026-12-27), and its 5 is a disk fault.
        private static bool IsHeld(IOException ex)
        {
            return HeldFile.IsHeldByAnother(ex) || (OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == 5);
        }
    }
}
