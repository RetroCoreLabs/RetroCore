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
    /// The PAL VIC-II: 312 lines of 63 clocks ([B] 3.4). With <see cref="Vic2Base.IsLaterChip"/> it is an 8565, or an
    /// 8566 without its two extra registers.
    /// </summary>
    [Chip(985248,
        Name = "MOS 6569 VIC-II",
        Description = "Video Interface Chip (VIC-II), PAL: 40 x 25 characters, 320 x 200 dots, 8 sprites",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6569",
        Year = 1983)]
    [ChipRegisterMap(typeof(Vic2Register))]
    public sealed class MOS6569 : Vic2Base
    {
        /// <summary>
        /// Makes the chip.
        /// </summary>
        /// <param name="startAddress">
        /// Address of the first register, $D000 on the C64.
        /// </param>
        /// <param name="name">
        /// The name shown to the user.
        /// </param>
        public MOS6569(uint startAddress = 0xD000, string name = "MOS6569")
            : base(startAddress, Vic2Timing.Pal(), name)
        {
        }
    }
}
