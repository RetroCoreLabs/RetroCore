//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum
{
    /// <summary>
    /// The Sinclair ZX Spectrum hardware variants. One <c>[Machine]</c> class
    /// covers the whole family via this enum (the enum-variant pattern). Adding a
    /// new model is: add a value here, add a row to <see cref="ZXSpectrumConfig.ForVariant"/>,
    /// and supply its ROM bytes.
    /// </summary>
    public enum ZXSpectrumVariant
    {
        /// <summary>
        /// ZX Spectrum 16K (1982): the 48K with memory at <c>$4000</c> to <c>$7FFF</c> only.
        /// </summary>
        Spectrum16K,

        /// <summary>ZX Spectrum 48K (1982) — the default and the banner-regression target.</summary>
        Spectrum48K,

        /// <summary>ZX Spectrum+ (1984) — electrically identical to the 48K; plastic keyboard, larger case, reset button.</summary>
        SpectrumPlus,

        /// <summary>ZX Spectrum 128 "Toastrack" (1985 ES / 1986 UK) — 128 KB bank paging, AY-3-8912, RGB out, improved BASIC.</summary>
        Spectrum128,

        /// <summary>
        /// ZX Spectrum +2 (1986), made by Amstrad: the 128 with its own two ROMs, a built-in cassette recorder and two
        /// joystick sockets.
        /// </summary>
        SpectrumPlus2,

        /// <summary>
        /// ZX Spectrum +2A, made by Amstrad: four ROMs, the second paging port <c>$1FFD</c> with its memory maps of RAM
        /// only, a printer port, and the cassette recorder of the +2. The +3 without the disk controller and drive.
        /// </summary>
        SpectrumPlus2A,

        /// <summary>
        /// ZX Spectrum +3, made by Amstrad: the +2A board with a uPD765A disk controller and a built-in drive for
        /// 3 inch disks in place of the cassette recorder.
        /// </summary>
        SpectrumPlus3
    }
}
