//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The PAL-B VIC-II (MOS 6569, and the 8565 with <see cref="Vic2Base.IsLaterChip"/> set): 63 cycles per line, 312 raster
    /// lines, ≈50.12 Hz. Used by the PAL Commodore 64 and the 40-column path of
    /// the PAL Commodore 128.
    /// </summary>
    /// <remarks>
    /// The PAL/NTSC engine is shared in <see cref="Vic2Base"/>; this class only
    /// pins the timing to <see cref="VicTiming.Pal"/>. The chip is clocked at the
    /// PAL φ0 dot-clock of 985248 Hz (one <see cref="Vic2Base.Tick"/> per cycle).
    /// </remarks>
    [Chip(985248,
        Name = "MOS 6569 VIC-II",
        Description = "Video Interface Chip II (VIC-II) — PAL-B, 320x200, 8 sprites, raster IRQ",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6569",
        Year = 1982)]
    [ChipRegisterMap(typeof(VReg))]
    public sealed class MOS6569 : Vic2Base
    {
        /// <summary>
        /// Construct a PAL VIC-II mapped at <paramref name="startAddress"/>
        /// (typically <c>$D000</c> on the C64).
        /// </summary>
        /// <param name="startAddress">Base address of the register block.</param>
        /// <param name="name">Diagnostic name.</param>
        public MOS6569(uint startAddress = 0xD000, string name = "MOS6569")
            : base(startAddress, VicTiming.Pal(), name)
        {
        }
    }
}
