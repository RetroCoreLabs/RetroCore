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
    /// What port $1FFD of the Spectrum +2A and +3 holds.
    /// </summary>
    /// <remarks>
    /// "ZX Spectrum +3" manual (Amstrad), chapter 8, part 24.
    /// </remarks>
    public enum SpectrumPlus3PagingRegister
    {
        /// <summary>
        /// Memory map, disk motor and printer strobe. Write only; shows the value last written.
        /// </summary>
        [Description("Memory map, disk motor and printer strobe. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(SpectrumPlus3PagingBits))]
        Paging = 0x00,
    }

    /// <summary>
    /// Port $1FFD.
    /// </summary>
    [Flags]
    public enum SpectrumPlus3PagingBits : byte
    {
        /// <summary>
        /// Memory map of RAM only (0 = a ROM at $0000).
        /// </summary>
        [Description("Memory map of RAM only (0 = a ROM at $0000)")]
        RamOnly = 1 << 0,

        /// <summary>
        /// With RAM only: low bit of the map number.
        /// </summary>
        [Description("With RAM only: low bit of the map number")]
        MapLow = 1 << 1,

        /// <summary>
        /// High bit of the ROM number; with RAM only, high bit of the map number.
        /// </summary>
        [Description("High bit of the ROM number; with RAM only, high bit of the map number")]
        RomHigh = 1 << 2,

        /// <summary>
        /// Disk motor on.
        /// </summary>
        [Description("Disk motor on")]
        DiskMotor = 1 << 3,

        /// <summary>
        /// Printer strobe (active low).
        /// </summary>
        [Description("Printer strobe (active low)")]
        PrinterStrobe = 1 << 4,
    }
}
