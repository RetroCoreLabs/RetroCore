//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICI
{
    /// <summary>
    /// The PAL VIC-I (MOS 6561): the combined video + sound chip of the PAL
    /// VIC-20. 71 cycles per line, 312 raster lines, ≈1.108 MHz chip clock.
    /// </summary>
    /// <remarks>
    /// The PAL/NTSC engine is shared in <see cref="Vic1Base"/>; this class only
    /// pins the timing. The PAL raster geometry (312 lines / 71 cycles) is the
    /// documented VIC-20 PAL value.
    /// </remarks>
    [Chip(1108405,
        Name = "MOS 6561 VIC-I",
        Description = "Video Interface Chip (VIC-I) — PAL VIC-20 video + sound, character cells",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6561",
        Year = 1980)]
    [ChipRegisterMap(typeof(Vic1Register))]
    public sealed class MOS6561 : Vic1Base
    {
        /// <summary>
        /// Construct a PAL VIC-I mapped at <paramref name="startAddress"/>
        /// (typically <c>$9000</c> on the VIC-20).
        /// </summary>
        /// <param name="startAddress">
        /// Base address of the register block.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public MOS6561(uint startAddress = 0x9000, string name = "MOS6561")
            : base(startAddress, totalLines: 312, cyclesPerLine: 71, clockHz: 1108405f, refreshRate: 50.0, name)
        {
        }
    }
}
