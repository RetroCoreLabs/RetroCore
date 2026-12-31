//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Machines.Coco.Cartridge
{
    /// <summary>
    /// The drive and head register of the IDE card. New; the register map itself is good.
    /// </summary>
    [Flags]
    public enum CocoIdeDriveBits : byte
    {
        /// <summary>
        /// Head, or bits 27 to 24 of the block number.
        /// </summary>
        [Description("Head, or bits 27 to 24 of the block number")]
        Head = 0x0F,

        /// <summary>
        /// 1 = second drive, 0 = first.
        /// </summary>
        [Description("1 = second drive, 0 = first")]
        Drive1 = 1 << 4,

        /// <summary>
        /// Block numbers (0 = cylinder, head, sector).
        /// </summary>
        [Description("Block numbers (0 = cylinder, head, sector)")]
        Lba = 1 << 6,
    }
}
