//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// What the ULA does in one T-state of a line.
    /// </summary>
    /// <remarks>
    /// A T-state can have two of them: a cell goes to the output in the same T-state in which the bitmap byte of the
    /// next cell is fetched. The output comes first.
    /// </remarks>
    [Flags]
    internal enum UlaStep : byte
    {
        /// <summary>
        /// No fetch and nothing new at the output.
        /// </summary>
        Nothing = 0,

        /// <summary>
        /// Read the bitmap byte of the next cell from the picture memory.
        /// </summary>
        FetchBitmap = 1 << 0,

        /// <summary>
        /// Read the attribute byte of the same cell.
        /// </summary>
        FetchAttribute = 1 << 1,

        /// <summary>
        /// Move the two bytes to the output: they make the next 8 pixels.
        /// </summary>
        ShowCell = 1 << 2,

        /// <summary>
        /// Move the border colour to the output: it makes the next 8 pixels.
        /// </summary>
        ShowBorder = 1 << 3,
    }
}
