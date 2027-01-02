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

        /// <summary>ZX Spectrum +2A (1987) — +3 ROM set, $1FFD special paging. Follow-up.</summary>
        SpectrumPlus2A,

        /// <summary>ZX Spectrum +3 (1987) — adds the 3" floppy (uPD765A). Follow-up.</summary>
        SpectrumPlus3
    }
}
