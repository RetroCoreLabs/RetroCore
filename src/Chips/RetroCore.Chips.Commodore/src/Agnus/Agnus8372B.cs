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
    /// Agnus 8372B, the Agnus of the enhanced chip set in the Amiga 3000, in PAL mode. It reaches 2 MB of chip memory.
    /// </summary>
    /// <remarks>
    /// A program can set the length of a line and of a picture and switch between PAL and NTSC counts (see
    /// <see cref="AmigaBeam"/>). Source: Amiga Hardware Reference Manual, appendix C.
    /// </remarks>
    [Chip(3546895,
        Name = "Agnus 8372B",
        Description = "Amiga beam counters, DMA, copper and blitter, enhanced chip set, PAL",
        Manufacturer = "Commodore",
        PartNumber = "8372B",
        Year = 1990)]
    [ChipIndirectRegisterMap(typeof(EnhancedAgnusRegister), RegisterWidthBytes = 2)]
    public sealed class Agnus8372B : AgnusBase
    {
        private static readonly AgnusModel s_model = new AgnusModel { PointerMask = 0x1FFFFF, Identity = 0x20, Enhanced = true };

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="chipRam">
        /// The chip memory, shared with the processor. A power of two in size, at most 2 MB.
        /// </param>
        /// <param name="registerBus">
        /// The path to the registers of the other chips.
        /// </param>
        public Agnus8372B(byte[] chipRam, RegisterWriter registerBus) : base("Agnus 8372B", s_model, chipRam, registerBus)
        {
        }
    }
}
