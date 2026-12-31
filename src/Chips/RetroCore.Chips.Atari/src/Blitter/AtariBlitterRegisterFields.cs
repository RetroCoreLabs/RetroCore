//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Atari.Blitter
{
    /// <summary>
    /// $FF8A3A.
    /// </summary>
    [Flags]
    public enum AtariBlitterHopBits : byte
    {
        /// <summary>
        /// 0 = all ones, 1 = halftone, 2 = source, 3 = source AND halftone.
        /// </summary>
        [Description("0 = all ones, 1 = halftone, 2 = source, 3 = source AND halftone")]
        Operation = 0x03,
    }

    /// <summary>
    /// $FF8A3B.
    /// </summary>
    [Flags]
    public enum AtariBlitterLopBits : byte
    {
        /// <summary>
        /// 0 = all zeros, 3 = source, 5 = destination, 6 = XOR, 7 = OR, 15 = all ones.
        /// </summary>
        [Description("0 = all zeros, 3 = source, 5 = destination, 6 = XOR, 7 = OR, 15 = all ones")]
        Operation = 0x0F,
    }
}
