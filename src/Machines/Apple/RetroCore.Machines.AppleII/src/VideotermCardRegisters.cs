//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Videoterm Installation and Operation Manual, chapter 5, pages 5-12 and 5-13: the four pages of the RAM and the address that chooses them
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// State of the Videoterm card outside its 6845.
    /// </summary>
    public enum VideotermCardRegister
    {
        /// <summary>
        /// What the last access to the card's addresses chose.
        /// </summary>
        [Description("What the last access to the card's addresses chose")]
        [ChipRegisterBits(typeof(VideotermLatchBits), Access = RegisterAccess.ReadOnly)]
        AddressLatch = 0,
    }

    /// <summary>
    /// Address lines 1 to 3 as the card keeps them.
    /// </summary>
    [Flags]
    public enum VideotermLatchBits : byte
    {
        /// <summary>
        /// Characters of 8 dots and not 9, bit 1.
        /// </summary>
        [Description("Characters of 8 dots and not 9, bit 1")]
        NarrowCharacters = 1 << 1,

        /// <summary>
        /// RAM page at $CC00-$CDFF, bits 2-3.
        /// </summary>
        [Description("RAM page at $CC00-$CDFF, bits 2-3: 512 bytes each")]
        RamPage = 3 << 2,
    }
}
