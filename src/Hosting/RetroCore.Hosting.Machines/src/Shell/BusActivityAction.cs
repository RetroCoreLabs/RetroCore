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

        /// <summary>Shows the page of every bus that records, in order.</summary>
        ShowTimeline,

        /// <summary>Shows the page of the bus that was in front before it.</summary>
        ShowSelectedBus,

        /// <summary>Shows what happened as transfers in words.</summary>
        ShowStory,

        /// <summary>Shows every single record.</summary>
        ShowRecords,

        /// <summary>Lets the pages stand still (on) or go along again (off).</summary>
        Freeze,

        /// <summary>Chooses a transfer by its number, or the newest.</summary>
        Transfer,

        /// <summary>Goes to the next transfer that went wrong.</summary>
        NextProblem,

        /// <summary>Shows a part of the chosen transfer: steps, bytes, records or lines; off closes the details.</summary>
        Detail,

        /// <summary>Moves the time line: whole, transfer, now, in or out.</summary>
        Time,
    }
}
