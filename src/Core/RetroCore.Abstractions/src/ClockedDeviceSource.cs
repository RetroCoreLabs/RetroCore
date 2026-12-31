//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions
{
    /// <summary>
    /// Gives the devices that the clock of a machine steps at this moment, in the order they were given to it.
    /// </summary>
    /// <returns>
    /// The devices. A card that was pulled out is no longer among them.
    /// </returns>
    public delegate IReadOnlyList<object> ClockedDeviceSource();
}
