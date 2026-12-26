//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// The kinds of bus resource a card can claim.
    /// </summary>
    public enum IsaResourceKind
    {
        /// <summary>
        /// A run of I/O ports.
        /// </summary>
        IoPorts,

        /// <summary>
        /// A memory window the card answers (RAM, a frame buffer).
        /// </summary>
        Memory,

        /// <summary>
        /// An option ROM the card puts in the C0000h-EFFFFh area. It is memory, so it clashes with
        /// another card's memory window as well as with another ROM.
        /// </summary>
        OptionRom,

        /// <summary>
        /// An interrupt line, named by its pin on the slot (2 to 7, 10, 11, 12, 14, 15).
        /// </summary>
        Irq,

        /// <summary>
        /// A DMA channel (0 to 3, 5 to 7).
        /// </summary>
        Dma,
    }
}
