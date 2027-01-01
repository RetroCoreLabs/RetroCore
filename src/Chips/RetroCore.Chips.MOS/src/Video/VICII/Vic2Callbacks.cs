//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Reads the memory the chip sees.
    /// </summary>
    /// <param name="address">
    /// The 14-bit address the chip puts out.
    /// </param>
    /// <returns>
    /// The byte in bits 7-0 and the colour RAM in bits 11-8: the chip has 12 data lines ([B] 2.4.2).
    /// </returns>
    public delegate ushort Vic2MemoryFetch(ushort address);

    /// <summary>
    /// Tells whether the chip sees the character ROM at an address.
    /// </summary>
    /// <param name="address">
    /// The 14-bit address the chip puts out.
    /// </param>
    /// <returns>
    /// True for the character ROM.
    /// </returns>
    public delegate bool Vic2AddressCheck(ushort address);

    /// <summary>
    /// Gives the byte on the data bus of the processor.
    /// </summary>
    /// <returns>
    /// The byte.
    /// </returns>
    public delegate byte Vic2ProcessorBus();

    /// <summary>
    /// Gets the level of the chip's BA output when it changes ([B] 2.4.3).
    /// </summary>
    /// <param name="low">
    /// True while BA is low: the processor stops at its next read.
    /// </param>
    public delegate void Vic2BaOutput(bool low);
}
