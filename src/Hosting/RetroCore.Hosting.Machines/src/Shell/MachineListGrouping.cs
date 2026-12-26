//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// How the "All" section of the machine list is divided.
    /// </summary>
    public enum MachineListGrouping
    {
        /// <summary>One heading per CPU family.</summary>
        Cpu,

        /// <summary>One heading per maker of the machine.</summary>
        Brand,

        /// <summary>No headings: one list in alphabetical order.</summary>
        Alphabetical,
    }
}
