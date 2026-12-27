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
    /// The genuine 1571 drive ROM for the tests of this project: one lookup, used by every test
    /// that runs the real ROM.
    /// </summary>
    /// <remarks>
    /// The ROM is Commodore copyright and is not in the repository. It is read from the installed
    /// drive ROM folder, <c>Drives/1571/ROMs</c> under the data folder in use, through the one
    /// lookup for drive ROMs (<see cref="TestRoms.DriveRomBytes"/>). When it is not
    /// installed the test FAILS with the standard "ROM not installed" text; it is never skipped.
    /// </remarks>
    internal static class Lle1571TestRom
    {
        /// <summary>Size of a good 1571 ROM image: 32 KB (the drive maps it at $8000-$FFFF).</summary>
        public const int RomSize = 0x8000;

        /// <summary>
        /// Reads the installed 1571 ROM, and fails the test when there is none of the right size.
        /// </summary>
        /// <returns>The 32 KB ROM image; never <see langword="null"/>.</returns>
        public static byte[] Load()
        {
            return TestRoms.DriveRomBytes(Lle1571Drive.DriveDisplayName, Lle1571Drive.DriveFolderName,
                Lle1571Drive.RomFileNames, Lle1571Drive.RomImageSize);
        }
    }
}
