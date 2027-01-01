//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/video/tms9927.cpp
//   license:BSD-3-Clause, copyright-holders:Aaron Giles
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.ComponentModel;

namespace RetroCore.Chips.TexasInstruments
{
    /// <summary>
    /// R1 as fields. New; to be used in the map in place of the single bits.
    /// </summary>
    [Flags]
    public enum Tms9927HorizontalSyncFields : byte
    {
        /// <summary>
        /// Delay before the horizontal sync, in characters, minus 1.
        /// </summary>
        [Description("Delay before the horizontal sync, in characters, minus 1")]
        HsyncDelay = 0x07,

        /// <summary>
        /// Width of the horizontal sync, in characters, minus 1.
        /// </summary>
        [Description("Width of the horizontal sync, in characters, minus 1")]
        HsyncWidth = 0x78,

        /// <summary>
        /// Interlaced picture.
        /// </summary>
        [Description("Interlaced picture")]
        Interlaced = 1 << 7,
    }

    /// <summary>
    /// R2 as fields.
    /// </summary>
    [Flags]
    public enum Tms9927RowFields : byte
    {
        /// <summary>
        /// Characters in a row: 0 to 7 = 20, 32, 40, 64, 72, 80, 96, 132.
        /// </summary>
        [Description("Characters in a row: 0 to 7 = 20, 32, 40, 64, 72, 80, 96, 132")]
        CharactersPerRow = 0x07,

        /// <summary>
        /// Lines in a row, minus 1.
        /// </summary>
        [Description("Lines in a row, minus 1")]
        ScansPerRow = 0x78,
    }

    /// <summary>
    /// R3 as fields.
    /// </summary>
    [Flags]
    public enum Tms9927SkewFields : byte
    {
        /// <summary>
        /// Rows on the screen, minus 1.
        /// </summary>
        [Description("Rows on the screen, minus 1")]
        Rows = 0x3F,

        /// <summary>
        /// Delay of sync, blank and cursor.
        /// </summary>
        [Description("Delay of sync, blank and cursor")]
        Skew = 0xC0,
    }

    /// <summary>
    /// R6 and the cursor row as a field.
    /// </summary>
    [Flags]
    public enum Tms9927RowNumberFields : byte
    {
        /// <summary>
        /// Row number.
        /// </summary>
        [Description("Row number")]
        Row = 0x3F,
    }
}
