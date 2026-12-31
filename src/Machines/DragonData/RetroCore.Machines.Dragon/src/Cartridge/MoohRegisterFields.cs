//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// Init1 of the MOOH memory mapping, $FF91.
    /// </summary>
    [Flags]
    public enum MoohInit1Bits : byte
    {
        /// <summary>
        /// 1 = task 1, 0 = task 0.
        /// </summary>
        [Description("1 = task 1, 0 = task 0")]
        Task1 = 1 << 0,
    }

    /// <summary>
    /// A task register of the MOOH.
    /// </summary>
    [Flags]
    public enum MoohBlockBits : byte
    {
        /// <summary>
        /// Number of the 8 KB block.
        /// </summary>
        [Description("Number of the 8 KB block")]
        Block = 0x3F,
    }

    /// <summary>
    /// The MOOH ROM bank register as fields.
    /// </summary>
    [Flags]
    public enum MoohRomBankFields : byte
    {
        /// <summary>
        /// Bank; in 16 KB mode bit 0 is not used.
        /// </summary>
        [Description("Bank; in 16 KB mode bit 0 is not used")]
        Bank = 0x07,

        /// <summary>
        /// Banks of 16 KB (0 = 8 KB).
        /// </summary>
        [Description("Banks of 16 KB (0 = 8 KB)")]
        SixteenK = 1 << 3,

        /// <summary>
        /// No more changes until a reset.
        /// </summary>
        [Description("No more changes until a reset")]
        Locked = 1 << 4,
    }
}
