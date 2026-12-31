//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR89C100 SBus Master I/O Controller (Sun part 801-3137-10, part two), DMA2 section
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The one register of the identity window.
    /// </summary>
    public enum Dma2IdRegisterMap
    {
        /// <summary>
        /// Fixed identity word.
        /// </summary>
        [Description("Fixed identity word")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Identity = 0x0,
    }
}
