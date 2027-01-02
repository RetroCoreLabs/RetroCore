//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop.Controls
{
    /// <summary>A page of the Bus Activity window.</summary>
    public interface IBusPage
    {
        /// <summary>Gets its row of buttons.</summary>
        BusToolRow Tools { get; }

        /// <summary>Gets its story and records; the page of the memory has records only.</summary>
        BusStoryArea? Lists { get; }

        /// <summary>Reads the machine. Called under its lock.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="buses">Its buses.</param>
        /// <param name="isRunning">Whether it runs.</param>
        void Read(MachineBase machine, IReadOnlyList<DebugBusEntry> buses, bool isRunning);

        /// <summary>Shows what was read.</summary>
        void Draw();

        /// <summary>Gives the words for the left of the bottom row.</summary>
        /// <returns>What was recorded.</returns>
        string StatusText();

        /// <summary>Gives the words for the right of the bottom row.</summary>
        /// <returns>What is kept.</returns>
        string KeptText();
    }
}
