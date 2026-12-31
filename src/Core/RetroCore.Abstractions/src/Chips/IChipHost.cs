//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Implemented by a device on the bus that has chips of its own which the bus does not know: a card with its own
    /// processor, or a card that hands its registers to a chip. The tools list those chips after the device.
    /// </summary>
    public interface IChipHost
    {
        /// <summary>
        /// The chips on the device, in the order they are listed.
        /// </summary>
        IReadOnlyList<object> ChipsOnBoard { get; }
    }
}
