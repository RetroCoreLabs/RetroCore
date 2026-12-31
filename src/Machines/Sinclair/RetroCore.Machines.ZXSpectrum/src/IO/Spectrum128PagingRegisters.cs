//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.ZXSpectrum.IO
{
    /// <summary>
    /// What port $7FFD of the Spectrum 128 holds.
    /// </summary>
    /// <remarks>
    /// World of Spectrum, 128K reference, section Memory.
    /// </remarks>
    public enum Spectrum128PagingRegister
    {
        /// <summary>
        /// Memory paging. Write only; shows the value last written.
        /// </summary>
        [Description("Memory paging. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(Spectrum128PagingBits))]
        Paging = 0x00,
    }

    /// <summary>
    /// Port $7FFD.
    /// </summary>
    [Flags]
    public enum Spectrum128PagingBits : byte
    {
        /// <summary>
        /// RAM bank at $C000.
        /// </summary>
        [Description("RAM bank at $C000")]
        RamBank = 0x07,

        /// <summary>
        /// Screen from bank 7 (0 = bank 5).
        /// </summary>
        [Description("Screen from bank 7 (0 = bank 5)")]
        ShadowScreen = 1 << 3,

        /// <summary>
        /// ROM: 1 = 48 BASIC, 0 = 128.
        /// </summary>
        [Description("ROM: 1 = 48 BASIC, 0 = 128")]
        Rom48 = 1 << 4,

        /// <summary>
        /// No more changes until a reset.
        /// </summary>
        [Description("No more changes until a reset")]
        Locked = 1 << 5,
    }
}
