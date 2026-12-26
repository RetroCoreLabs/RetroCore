//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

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
