//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.SAM.MC6883
{
    /// <summary>
    /// V2 to V0.
    /// </summary>
    [Flags]
    public enum SamVdgModeBits : byte
    {
        /// <summary>
        /// 0 text and block graphics, 1 G1C and G1R, 2 G2C, 3 G2R, 4 G3C, 5 G3R, 6 G6C and G6R, 7 plain count.
        /// </summary>
        [Description("0 text and block graphics, 1 G1C and G1R, 2 G2C, 3 G2R, 4 G3C, 5 G3R, 6 G6C and G6R, 7 plain count")]
        Mode = 0x07,
    }

    /// <summary>
    /// F6 to F0.
    /// </summary>
    [Flags]
    public enum SamDisplayOffsetBits : byte
    {
        /// <summary>
        /// Start of the screen, in steps of 512 bytes.
        /// </summary>
        [Description("Start of the screen, in steps of 512 bytes")]
        Offset = 0x7F,
    }

    /// <summary>
    /// P1.
    /// </summary>
    [Flags]
    public enum SamPageBits : byte
    {
        /// <summary>
        /// 1 = the upper 32 KB.
        /// </summary>
        [Description("1 = the upper 32 KB")]
        Upper = 1 << 0,
    }

    /// <summary>
    /// R1 and R0.
    /// </summary>
    [Flags]
    public enum SamRateBits : byte
    {
        /// <summary>
        /// 0 = slow, 1 = fast for ROM and I/O only, 2 or 3 = fast.
        /// </summary>
        [Description("0 = slow, 1 = fast for ROM and I/O only, 2 or 3 = fast")]
        Rate = 0x03,
    }

    /// <summary>
    /// M1 and M0.
    /// </summary>
    [Flags]
    public enum SamMemoryBits : byte
    {
        /// <summary>
        /// 0 = 4 KB, 1 = 16 KB, 2 = 64 KB, 3 = static memory.
        /// </summary>
        [Description("0 = 4 KB, 1 = 16 KB, 2 = 64 KB, 3 = static memory")]
        Size = 0x03,
    }

    /// <summary>
    /// TY.
    /// </summary>
    [Flags]
    public enum SamMapBits : byte
    {
        /// <summary>
        /// 1 = RAM up to $FEFF, 0 = ROM from $8000.
        /// </summary>
        [Description("1 = RAM up to $FEFF, 0 = ROM from $8000")]
        AllRam = 1 << 0,
    }
}
