//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The three mode bits together ([B] 3.7.3).
    /// </summary>
    [Flags]
    public enum Vic2GraphicsMode : byte
    {
        /// <summary>
        /// Text.
        /// </summary>
        Text = 0,

        /// <summary>
        /// MCM: multicolour, two bits for a dot.
        /// </summary>
        Mcm = 1,

        /// <summary>
        /// BMM: bitmap.
        /// </summary>
        Bmm = 2,

        /// <summary>
        /// ECM: extended colour. Together with one of the others the picture is black.
        /// </summary>
        Ecm = 4,
    }
}
