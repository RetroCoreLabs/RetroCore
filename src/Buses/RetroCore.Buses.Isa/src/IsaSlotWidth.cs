//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// The width of an ISA slot, or the width a card needs.
    /// </summary>
    /// <remarks>
    /// An 8-bit slot is the PC/XT connector alone. A 16-bit slot is the AT slot: the same 8-bit
    /// connector with a second connector behind it for the upper data byte, the upper address
    /// lines, five more interrupt lines and four more DMA channels. An 8-bit card fits either
    /// slot; a 16-bit card fits only a 16-bit slot. The IBM announcement of the PC AT (letter
    /// 184-097, 14 August 1984) says it the same way: "Six of the slots support either the
    /// advanced 16-bit or 8-bit option cards. Two support 8-bit option cards only."
    /// </remarks>
    public enum IsaSlotWidth
    {
        /// <summary>
        /// The 8-bit PC/XT connector: IRQ 2 to 7 and DMA channels 1 to 3.
        /// </summary>
        Bits8 = 8,

        /// <summary>
        /// The 16-bit AT connector pair: also IRQ 10, 11, 12, 14 and 15 and DMA channels 0, 5, 6
        /// and 7.
        /// </summary>
        Bits16 = 16,
    }
}
