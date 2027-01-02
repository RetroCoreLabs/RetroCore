//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>
    /// How the values of a filter field are written.
    /// </summary>
    public enum BusFilterFieldForm
    {
        /// <summary>One of a fixed list of names, as in <c>kind:read,write</c>.</summary>
        Names,

        /// <summary>A hex number or a range of them, as in <c>port:3F8-3FF</c>.</summary>
        HexNumber,

        /// <summary>A decimal number or a range of them, as in <c>target:0-3</c>.</summary>
        DecimalNumber,
    }
}
