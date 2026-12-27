//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>What a <c>ui.bus.*</c> command does with the bus activity window.</summary>
    public enum BusActivityAction
    {
        /// <summary>Opens it, or brings it to the front.</summary>
        Open,

        /// <summary>Closes it.</summary>
        Close,

        /// <summary>Selects a bus.</summary>
        Select,

        /// <summary>Shows the timeline of every bus that records.</summary>
        ShowTimeline,

        /// <summary>Shows the picture of the selected bus.</summary>
        ShowSelectedBus,
    }
}
