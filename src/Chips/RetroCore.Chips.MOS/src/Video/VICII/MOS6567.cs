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
    /// The NTSC VIC-II, 6567R8: 263 lines of 65 clocks ([B] 3.4). With <see cref="Vic2Base.IsLaterChip"/> it is an
    /// 8562, or an 8564 without its two extra registers.
    /// </summary>
    [Chip(1022727,
        Name = "MOS 6567 VIC-II",
        Description = "Video Interface Chip (VIC-II), NTSC: 40 x 25 characters, 320 x 200 dots, 8 sprites",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6567",
        Year = 1982)]
    [ChipRegisterMap(typeof(Vic2Register))]
    public sealed class MOS6567 : Vic2Base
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
        public MOS6567(uint startAddress = 0xD000, string name = "MOS6567")
            : base(startAddress, Vic2Timing.Ntsc(), name)
        {
        }
    }
}
