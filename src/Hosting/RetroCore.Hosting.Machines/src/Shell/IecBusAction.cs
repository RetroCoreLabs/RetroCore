//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>What a <c>ui.iec.*</c> command does with the page of the IEC bus in the bus activity window.</summary>
    public enum IecBusAction
    {
        /// <summary>Opens it, or brings it to the front.</summary>
        Open,

        /// <summary>Closes it.</summary>
        Close,

        /// <summary>Chooses a transfer; number 0 follows the newest.</summary>
        Choose,

        /// <summary>Shows the data bytes.</summary>
        ShowData,

        /// <summary>Shows the command bytes.</summary>
        ShowCommands,

        /// <summary>Shows the earlier part of a long transfer's lines.</summary>
        Earlier,

        /// <summary>Shows the later part.</summary>
        Later,

        /// <summary>Makes the picture of the lines twice as wide.</summary>
        ZoomIn,

        /// <summary>Makes it half as wide.</summary>
        ZoomOut,
    }
}
