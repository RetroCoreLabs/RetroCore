//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;

namespace RetroCore.Machines.ZXSpectrum.Rom
{
    /// <summary>
    /// Disk-presence helpers for the ZX Spectrum ROM images. No ROM is embedded in
    /// the assembly — every image (48.rom, 128-0.rom, 128-1.rom, plus2-0.rom, plus2-1.rom, plus3-40-0.rom and the like) is loaded from
    /// <c>ROOT/Machines/ZXSpectrum/ROMs</c> by the machine's <c>[MachineRom]</c>
    /// slots via the generic RomManager.
    /// </summary>
    public static class ZXSpectrumRoms
    {
        /// <summary>Size of a single ZX Spectrum ROM bank (16 KB).</summary>
        public const int BankSize = 16 * 1024;

        /// <summary>
        /// True when the 48K BASIC ROM (<c>48.rom</c>) is present on disk. The 48K
        /// and Spectrum+ models boot from it.
        /// </summary>
        public static bool Has48kRom => FileExists("48.rom", "48k.rom", "spectrum.rom", "48-english.rom");

        /// <summary>
        /// True when the 128K editor ROM (ROM 0, <c>128-0.rom</c>) is present on
        /// disk. The 128 boots its menu only when this file is supplied.
        /// </summary>
        public static bool Has128kRoms => FileExists("128-0.rom", "128-english-0.rom", "zxs128_0.rom");

        /// <summary>
        /// True when the 128's own ROM 1 (<c>128-1.rom</c>) is present on disk. The
        /// 128 menu needs this genuine ROM 1 — the plain 48K image is NOT a valid
        /// substitute (the editor cross-calls it via RST $28).
        /// </summary>
        public static bool Has128kRom1 => FileExists("128-1.rom", "128-english-1.rom", "zxs128_1.rom");

        /// <summary>
        /// True when both ROM files of the +2 (<c>plus2-0.rom</c> and <c>plus2-1.rom</c>) are present on disk. The +2
        /// starts in its menu only with both.
        /// </summary>
        public static bool HasPlus2Roms => FileExists("plus2-0.rom") && FileExists("plus2-1.rom");

        /// <summary>
        /// True when the four ROM files of the +2A and the +3 are present on disk in one version: <c>plus3-40-0.rom</c>
        /// to <c>plus3-40-3.rom</c>, or <c>plus3-41-0.rom</c> to <c>plus3-41-3.rom</c>. Both machines start in their
        /// menu only with all four.
        /// </summary>
        public static bool HasPlus3Roms => HasPlus3RomSet("40") || HasPlus3RomSet("41");

        private static bool HasPlus3RomSet(string version)
        {
            for (int n = 0; n < 4; n++)
            {
                if (!FileExists("plus3-" + version + "-" + n + ".rom")) return false;
            }
            return true;
        }

        private static bool FileExists(params string[] names)
        {
            string romDir = RetroCorePaths.GetMachineRomsRoot("ZXSpectrum");
            for (int i = 0; i < names.Length; i++)
            {
                if (File.Exists(Path.Combine(romDir, names[i]))) return true;
            }
            return false;
        }
    }
}
