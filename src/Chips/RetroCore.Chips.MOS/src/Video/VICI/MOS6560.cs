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
    /// The NTSC VIC-I (MOS 6560): the combined video + sound chip of the NTSC
    /// VIC-20. 65 cycles per line, 261 raster lines, ≈1.023 MHz chip clock.
    /// </summary>
    /// <remarks>
    /// Shares the engine in <see cref="Vic1Base"/> with the PAL <see cref="MOS6561"/>;
    /// only the timing differs. The NTSC raster geometry (261 lines / 65 cycles)
    /// is the documented VIC-20 NTSC value.
    /// </remarks>
    [Chip(1022727,
        Name = "MOS 6560 VIC-I",
        Description = "Video Interface Chip (VIC-I) — NTSC VIC-20 video + sound, character cells",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6560",
        Year = 1980)]
    [ChipRegisterMap(typeof(Vic1Register))]
    public sealed class MOS6560 : Vic1Base
    {
        /// <summary>
        /// Construct an NTSC VIC-I mapped at <paramref name="startAddress"/>
        /// (typically <c>$9000</c> on the VIC-20).
        /// </summary>
        /// <param name="startAddress">
        /// Base address of the register block.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public MOS6560(uint startAddress = 0x9000, string name = "MOS6560")
            : base(startAddress, totalLines: 261, cyclesPerLine: 65, clockHz: 1022727f, refreshRate: 60.0, name)
        {
        }
    }
}
