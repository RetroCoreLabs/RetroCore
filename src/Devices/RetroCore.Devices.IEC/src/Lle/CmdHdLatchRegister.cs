//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The one register in the upper memory of the hard disk drive that is not in a chip, as an offset from $8000.
    /// </summary>
    /// <remarks>
    /// Read out of the ROM of the drive, which reads the latch back at $DDB6 and writes it at $DEAD.
    /// </remarks>
    public enum CmdHdLatchRegister
    {
        /// <summary>
        /// Lamps of the front, on while the bit is 0, and the lock of the RAM. Keeps the last byte written.
        /// </summary>
        [Description("Lamps of the front, on while the bit is 0, and the lock of the RAM. Keeps the last byte written")]
        [ChipRegisterBits(typeof(CmdHdLatchBits), Access = RegisterAccess.ReadWrite)]
        LampLatch = 0xF00,
    }

    /// <summary>
    /// Bits of the lamp latch.
    /// </summary>
    [Flags]
    public enum CmdHdLatchBits : byte
    {
        /// <summary>
        /// 0 = activity lamp on.
        /// </summary>
        [Description("0 = activity lamp on")]
        Activity = 1 << 0,

        /// <summary>
        /// 0 = error lamp on.
        /// </summary>
        [Description("0 = error lamp on")]
        Error = 1 << 1,

        /// <summary>
        /// 0 = lamp of the SWAP 8 key on.
        /// </summary>
        [Description("0 = lamp of the SWAP 8 key on")]
        Swap8 = 1 << 2,

        /// <summary>
        /// 0 = lamp of the SWAP 9 key on.
        /// </summary>
        [Description("0 = lamp of the SWAP 9 key on")]
        Swap9 = 1 << 3,

        /// <summary>
        /// 1 = the RAM can be written, 0 = locked.
        /// </summary>
        [Description("1 = the RAM can be written, 0 = locked")]
        RamWritable = 1 << 5,

        /// <summary>
        /// 0 = GEOS lamp on.
        /// </summary>
        [Description("0 = GEOS lamp on")]
        Geos = 1 << 6,

        /// <summary>
        /// 0 = write protect lamp on.
        /// </summary>
        [Description("0 = write protect lamp on")]
        WriteProtect = 1 << 7,
    }
}
