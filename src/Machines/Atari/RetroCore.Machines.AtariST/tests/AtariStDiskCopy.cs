//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Mounts the user's own disk images for tests that let the guest write.
    /// </summary>
    internal static class AtariStDiskCopy
    {
        /// <summary>
        /// Mounts a copy in memory, so that the user's file is never written.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="slot">The storage slot; the disk is its unit 0.</param>
        /// <param name="path">The user's image.</param>
        /// <returns>True when mounted.</returns>
        public static bool Mount(AtariSTMachine machine, string slot, string path)
            => machine.Mount(slot, 0, new MemoryStream(File.ReadAllBytes(path)), Path.GetFileName(path), readOnly: false);
    }
}
