//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.IO.Compression;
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

        /// <summary>ProDOS 2.4.1, sectors in DOS 3.3 order.</summary>
        public static string ProDosDisk => Path.Combine(Home, "Media", "Disks", "ProDOS_2_4_1.dsk");

        /// <summary>CP/M 2.20B of the SoftCard.</summary>
        public static string CpmDisk => Path.Combine(Home, "Media", "Disks", "SoftCard CP-M 2.20B 44K.dsk");

        private static string Home => RetroCorePaths.GetMachineHome(typeof(AppleIIPlusMachine));

        /// <summary>Where a ROM belongs, whether it is there or not.</summary>
        /// <param name="file">The file name.</param>
        /// <returns>The full path.</returns>
        public static string Rom(string file) => Path.Combine(Home, "ROMs", file);

        /// <summary>
        /// The ROM of the //e that is not enhanced. It is not in the ROMs folder itself but in an archive there.
        /// </summary>
        /// <returns>The 32 KB of <c>apple2eu.rom</c>; null when the archive is not there.</returns>
        public static byte[]? UnenhancedRom()
        {
            if (!File.Exists(UnenhancedRomArchive)) return null;
            using ZipArchive archive = ZipFile.OpenRead(UnenhancedRomArchive);
            using Stream file = archive.GetEntry("apple2eu.rom")!.Open();
            using MemoryStream copy = new MemoryStream();
            file.CopyTo(copy);
            return copy.ToArray();
        }

        /// <summary>The archive with the ROM of the //e that is not enhanced.</summary>
        public static string UnenhancedRomArchive => Rom(Path.Combine("allroms", "apple_2e_unenhanced_rom.zip"));

        /// <summary>What a test says when a file it needs is not there.</summary>
        /// <param name="path">Where the test looked.</param>
        /// <returns>The text.</returns>
        public static string Missing(string path) => "File not installed. Wanted: " + path + ". Put the file there to run this test.";
    }
}
