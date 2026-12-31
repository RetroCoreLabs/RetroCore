//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Agnus
{
    /// <summary>
    /// Alice 8374, the Agnus of the advanced chip set (Amiga 1200, 4000, CD32), in PAL mode. It reaches 2 MB
    /// of chip memory, fetches up to eight planes, and moves 16, 32 or 64 bits of plane and sprite data in
    /// one memory slot.
    /// </summary>
    /// <remarks>
    /// A program can set the length of a line and of a picture and switch between PAL and NTSC counts (see
    /// <see cref="AmigaBeam"/>). Source: AA chip set specification.
    /// </remarks>
    [Chip(3546895,
        Name = "Alice 8374",
        Description = "Amiga beam counters, DMA, copper and blitter, advanced chip set, PAL",
        Manufacturer = "Commodore",
        PartNumber = "8374",
        Year = 1992)]
    [ChipIndirectRegisterMap(typeof(AliceRegister), RegisterWidthBytes = 2)]
    public sealed class Alice8374 : AgnusBase
    {
        // Revision 3 and 4 in PAL mode; it is the value programs count on.
        private static readonly AgnusModel s_model = new AgnusModel
        {
            PointerMask = 0x1FFFFF,
            Identity = 0x23,
            Enhanced = true,
            WideFetches = true
        };

        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="chipRam">
        /// The chip memory, shared with the processor. A power of two in size. The real chip reaches 2 MB.
        /// </param>
        /// <param name="registerBus">
        /// The path to the registers of the other chips.
        /// </param>
        /// <param name="wideData">
        /// The chip on the other end of the full width of the data bus: Lisa.
        /// </param>
        public Alice8374(byte[] chipRam, RegisterWriter registerBus, WideRegisterWriter wideData)
            : base("Alice 8374", s_model, chipRam, registerBus, wideData ?? throw new ArgumentNullException(nameof(wideData)))
        {
        }
    }
}
