//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Shared helpers for the C128 test suite — ROM discovery and building a booted
    /// machine from the repository ROM library. Centralised so the individual
    /// fixtures never duplicate this scaffolding.
    /// </summary>
    internal static class C128TestSupport
    {
        /// <summary>
        /// Walks up from the test assembly to the repository ROM library and returns
        /// the C128 ROM folder, or <c>null</c> when the (Commodore-copyright) ROMs are
        /// not present.
        /// </summary>
        public static string? FindRomDir()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C128Roms");
                if (File.Exists(Path.Combine(candidate, "kernal.bin")))
                {
                    return candidate;
                }
                dir = Path.GetDirectoryName(dir)!;
            }
            return null;
        }

        /// <summary>
        /// Builds a C128 with the genuine BASIC/KERNAL/CHARGEN ROMs, or <c>null</c>
        /// when the ROMs are not in the repository library (the caller should
        /// <see cref="Assert.Ignore(string)"/>).
        /// </summary>
        public static C128Machine? BuildBootMachine()
        {
            string? romDir = FindRomDir();
            if (romDir == null)
            {
                return null;
            }
            byte[] basicLo = File.ReadAllBytes(Path.Combine(romDir, "basic-4000-lo-part.bin"));
            byte[] basicHi = File.ReadAllBytes(Path.Combine(romDir, "basic-8000-hi-part.bin"));
            byte[] kernal = File.ReadAllBytes(Path.Combine(romDir, "kernal.bin"));
            byte[] chargen = File.ReadAllBytes(Path.Combine(romDir, "characters.bin"));

            // The C64-mode ROM (16 KB = C64 BASIC + C64 KERNAL) is optional; load it
            // when present so the GO64 tests can boot the C64 personality.
            string c64RomPath = Path.Combine(romDir, "c128_c64part.kernal.bin");
            byte[]? c64Rom = File.Exists(c64RomPath) ? File.ReadAllBytes(c64RomPath) : null;

            // The 4 KB Z80 BIOS is optional (deferred CP/M path); load it when present so
            // the dual-CPU tests can exercise real BIOS fetches.
            byte[]? z80Bios = LoadZ80Bios(romDir);

            return new C128Machine(basicLo, basicHi, kernal, chargen, c64Rom, z80Bios);
        }

        /// <summary>
        /// Loads the optional 4 KB Z80 BIOS image from the C128 ROM folder, or
        /// <c>null</c> when it is not present (the dual-CPU tests then exercise the
        /// framework with a synthetic Z80 program instead of real BIOS content).
        /// </summary>
        /// <param name="romDir">The C128 ROM folder returned by <see cref="FindRomDir"/>.</param>
        /// <returns>The Z80 BIOS bytes, or <c>null</c>.</returns>
        public static byte[]? LoadZ80Bios(string romDir)
        {
            string z80Path = Path.Combine(romDir, "z80bios.bin");
            return File.Exists(z80Path) ? File.ReadAllBytes(z80Path) : null;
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
