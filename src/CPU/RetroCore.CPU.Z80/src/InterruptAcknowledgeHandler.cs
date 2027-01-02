//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// The interrupt acknowledge cycle, for the device that asked.
    /// </summary>
    /// <returns>
    /// The byte the device puts on the data bus.
    /// </returns>
    public delegate byte InterruptAcknowledgeHandler();
}
