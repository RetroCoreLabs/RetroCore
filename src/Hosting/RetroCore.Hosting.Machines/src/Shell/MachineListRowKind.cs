//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// What one row of the machine list is.
    /// </summary>
    public enum MachineListRowKind
    {
        /// <summary>A section heading: Favourites, Recent or All.</summary>
        Section,

        /// <summary>A CPU or brand heading inside the All section.</summary>
        Group,

        /// <summary>A machine.</summary>
        Machine,
    }
}
