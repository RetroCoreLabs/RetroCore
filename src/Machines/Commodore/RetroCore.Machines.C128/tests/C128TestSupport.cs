//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Shared helpers for the C128 test suite — building a booted machine from the
    /// installed ROMs, and scanning the screen. Centralised so the individual
    /// fixtures never duplicate this scaffolding.
    /// </summary>
    internal static class C128TestSupport
    {
        /// <summary>
        /// Builds a C128 with the genuine ROMs, which the machine finds itself through its
        /// normal ROM lookup (the C128 ROM folder of the data folder in use): BASIC low and
        /// high, KERNAL, character ROM, the C64-mode ROM and the Z80 BIOS. When one of them
        /// is not installed the test FAILS with the ROM helper's text, which names the slot,
        /// the files wanted and the folder searched; it is never skipped.
        /// </summary>
        /// <returns>The machine, never <c>null</c>.</returns>
        public static C128Machine BuildBootMachine()
        {
            // The (Commodore-copyright) ROMs are not kept in the repository. Require fails the
            // test here when one of the four required ROMs is missing.
            TestRoms.Require(typeof(C128Machine));

            // The machine itself can run without the C64-mode ROM (16 KB = C64 BASIC + C64
            // KERNAL) and without the 4 KB Z80 BIOS, but the tests built on this machine boot
            // the C64 personality (GO64) and fetch real BIOS code on the Z80, so here a
            // missing one fails the test too.
            TestRoms.Bytes(typeof(C128Machine), "c64rom");
            TestRoms.Bytes(typeof(C128Machine), "z80bios");

            return new C128Machine();
        }

        /// <summary>
        /// SHA-1 of the US C128 KERNAL, Commodore part 318020-05 (measured on the installed
        /// file with sha1sum, 2026-12-26).
        /// </summary>
        public const string UsKernalSha1 = "ceb6e1a1bf7e08eb9cbc651afa29e26adccf38ab";

        /// <summary>
        /// SHA-1 of the Norwegian C128 KERNAL, Commodore part 325177-02 (measured on the
        /// installed file with sha1sum, 2026-12-26). A national KERNAL reads the CAPS LOCK
        /// (ASCII/DIN) key and has a second set of key tables; the US one has not.
        /// </summary>
        public const string NorwegianKernalSha1 = "ff57f6e26cb8d9ab5f270a1772c7bdb6cbbfc716";

        /// <summary>
        /// Builds a C128 as <see cref="BuildBootMachine()"/> does, with one known KERNAL
        /// version: the file in the C128 ROM folder that has the given SHA-1, whatever its
        /// name. For a test whose result depends on which KERNAL runs. The other ROMs come
        /// through the ROM lookup. Fails the test with the standard text when no installed
        /// file has that checksum.
        /// </summary>
        /// <param name="kernalSha1">
        /// SHA-1 of the wanted KERNAL, or null for the KERNAL the ROM lookup finds.
        /// </param>
        /// <returns>The machine, never <c>null</c>.</returns>
        public static C128Machine BuildBootMachine(string? kernalSha1)
        {
            if (kernalSha1 == null)
            {
                return BuildBootMachine();
            }
            byte[] kernal = TestRoms.MachineRomBySha1(typeof(C128Machine), "C128 KERNAL with SHA-1 " + kernalSha1, kernalSha1);
            return new C128Machine(
                TestRoms.Bytes(typeof(C128Machine), "basic-lo"),
                TestRoms.Bytes(typeof(C128Machine), "basic-hi"),
                kernal,
                TestRoms.Bytes(typeof(C128Machine), "chargen"),
                TestRoms.Bytes(typeof(C128Machine), "c64rom"),
                TestRoms.Bytes(typeof(C128Machine), "z80bios"));
        }

        /// <summary>
        /// Fails the test with the standard "ROM not installed" text when the ROM of a
        /// real-ROM disk drive is not in the drive's ROM folder of the data folder in use
        /// (<c>Drives/&lt;model&gt;/ROMs</c>). The attach of such a drive by kind refuses a
        /// missing ROM by itself; this gives the test's own text first, with the folder and
        /// the file names, through the one lookup for drive ROMs
        /// (<see cref="TestRoms.DriveRomBytes"/>).
        /// </summary>
        /// <param name="model">"1571", "1541" or "1581".</param>
        public static void RequireDriveRom(string model)
        {
            switch (model)
            {
                case "1541":
                    TestRoms.DriveRomBytes(Lle1541Drive.DriveDisplayName, Lle1541Drive.DriveFolderName, Lle1541Drive.RomFileNames, Lle1541Drive.RomImageSize);
                    break;
                case "1581":
                    TestRoms.DriveRomBytes(Lle1581Drive.DriveDisplayName, Lle1581Drive.DriveFolderName, Lle1581Drive.RomFileNames, Lle1581Drive.RomImageSize);
                    break;
                default:
                    TestRoms.DriveRomBytes(Lle1571Drive.DriveDisplayName, Lle1571Drive.DriveFolderName, Lle1571Drive.RomFileNames, Lle1571Drive.RomImageSize);
                    break;
            }
        }

        /// <summary>Scans the screen matrix at <paramref name="screenBase"/> for a screen-code sequence.</summary>
        /// <param name="c128">The machine to scan.</param>
        /// <param name="screenBase">Start of the 1000-byte text screen (the C128 native screen is at $0400).</param>
        /// <param name="codes">The screen-code sequence to find.</param>
        /// <returns><c>true</c> when the sequence appears anywhere in the screen matrix.</returns>
        public static bool ScreenContains(C128Machine c128, int screenBase, byte[] codes)
        {
            for (int baseAddr = screenBase; baseAddr <= screenBase + 1000 - codes.Length; baseAddr++)
            {
                bool match = true;
                for (int j = 0; j < codes.Length; j++)
                {
                    if (c128.Peek((uint)(baseAddr + j)) != codes[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
