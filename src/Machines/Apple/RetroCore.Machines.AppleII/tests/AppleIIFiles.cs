//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The ROMs and the disk of the Apple II tests. They are not in the repository: they are read from the
    /// machine's folder in the user's data folder.
    /// </summary>
    internal static class AppleIIFiles
    {
        /// <summary>The DOS 3.3 system disk.</summary>
        public static string Dos33Disk => Path.Combine(Home, "Media", "Disks", "Apple_DOS_v3.3_1980_Apple.do");

        private static string Home => RetroCorePaths.GetMachineHome(typeof(AppleIIMachine));

        /// <summary>Where a ROM belongs, whether it is there or not.</summary>
        /// <param name="file">The file name.</param>
        /// <returns>The full path.</returns>
        public static string Rom(string file) => Path.Combine(Home, "ROMs", file);

        /// <summary>What a test says when a file it needs is not there.</summary>
        /// <param name="path">Where the test looked.</param>
        /// <returns>The text.</returns>
        public static string Missing(string path) => "File not installed. Wanted: " + path + ". Put the file there to run this test.";
    }
}
