//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using NUnit.Framework;

using RetroCore.Devices.IEC.Lle;
using RetroCore.Testing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The genuine 1541 drive ROM for the tests of this project: one lookup, used by every test
    /// that runs the real ROM.
    /// </summary>
    /// <remarks>
    /// The ROM is Commodore copyright and is not in the repository. It is read from the installed
    /// drive ROM folder, <c>Drives/1541/ROMs</c> under a data folder
    /// (<see cref="TestRoms.InstalledFolder"/> lists the data folders tried). When it is not
    /// installed the test FAILS with the standard "ROM not installed" text; it is never skipped.
    /// </remarks>
    internal static class Lle1541TestRom
    {
        /// <summary>Size of a good 1541 ROM image: 16 KB (<see cref="Lle1541Drive.RomImageSize"/>).</summary>
        public const int RomSize = 0x4000;

        /// <summary>
        /// Reads the installed 1541 ROM, and fails the test when there is none of the right size.
        /// </summary>
        /// <returns>The 16 KB ROM image; never <see langword="null"/>.</returns>
        public static byte[] Load()
        {
            return TestRoms.DriveRomBytes(Lle1541Drive.DriveDisplayName, Lle1541Drive.DriveFolderName,
                Lle1541Drive.RomFileNames, Lle1541Drive.RomImageSize);
        }
    }
}
