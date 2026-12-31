//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Atari.Mmu
{
    /// <summary>
    /// $FF8001.
    /// </summary>
    [Flags]
    public enum AtariSTMmuBankBits : byte
    {
        /// <summary>
        /// Bank 1: 0 = 128 KB, 1 = 512 KB, 2 = 2 MB.
        /// </summary>
        [Description("Bank 1: 0 = 128 KB, 1 = 512 KB, 2 = 2 MB")]
        Bank1 = 0x03,

        /// <summary>
        /// Bank 0: 0 = 128 KB, 1 = 512 KB, 2 = 2 MB.
        /// </summary>
        [Description("Bank 0: 0 = 128 KB, 1 = 512 KB, 2 = 2 MB")]
        Bank0 = 0x0C,
    }
}
