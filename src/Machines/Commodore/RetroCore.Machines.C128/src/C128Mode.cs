//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// The Commodore 128's runtime personality. The machine powers on in
    /// <see cref="Native"/> mode and can switch to <see cref="C64"/> mode (GO64),
    /// where it behaves as a near-exact Commodore 64.
    /// </summary>
    /// <remarks>
    /// In <see cref="Native"/> mode the MOS 8722 MMU drives the banking (the 17 MMU
    /// registers decide which of the 128's memory resources are visible). In
    /// <see cref="C64"/> mode the MMU is effectively bypassed: the machine banks
    /// exactly like a Commodore 64 — the C64 PLA + the 8502 $00/$01 on-chip port
    /// (LORAM / HIRAM / CHAREN) select RAM / C64 BASIC ($A000) / C64 KERNAL ($E000) /
    /// character ROM / I/O. The transition is triggered when the C128 KERNAL writes
    /// the MMU mode-configuration register ($D505) with its C64-mode bit set (GO64),
    /// which resets the CPU into the C64 personality.
    /// </remarks>
    public enum C128Mode
    {
        /// <summary>Native 128 mode — the MOS 8722 MMU owns the banking (BASIC 7.0).</summary>
        Native,

        /// <summary>C64 (GO64) mode — banks like a Commodore 64 via the C64 PLA + the 8502 $00/$01 port.</summary>
        C64
    }
}
