//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Commodore.Agnus
{
    /// <summary>
    /// Agnus 8371, the PAL "Fat Agnus" of the original chip set. It reaches 512 KB of chip memory.
    /// </summary>
    [Chip(3546895,
        Name = "Agnus 8371",
        Description = "Amiga beam counters, DMA, copper and blitter, original chip set, PAL",
        Manufacturer = "Commodore",
        PartNumber = "8371",
        Year = 1987)]
    [ChipIndirectRegisterMap(typeof(AgnusRegister), RegisterWidthBytes = 2)]
    public sealed class Agnus8371 : AgnusBase
    {
        private static readonly AgnusModel s_model = new AgnusModel { PointerMask = 0x7FFFF, Identity = 0 };

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="chipRam">
        /// The chip memory, shared with the processor. A power of two in size, at most 512 KB: this
        /// chip's pointers have 19 bits.
        /// </param>
        /// <param name="registerBus">
        /// The path to the registers of the other chips.
        /// </param>
        public Agnus8371(byte[] chipRam, RegisterWriter registerBus) : base("Agnus 8371", s_model, chipRam, registerBus)
        {
        }
    }
}
