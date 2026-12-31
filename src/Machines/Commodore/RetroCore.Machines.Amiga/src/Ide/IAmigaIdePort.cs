//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Machines.Amiga.Ide
{
    // The IDE port of a board, whichever chip it hangs on.
    internal interface IAmigaIdePort : IWordBusDevice
    {
        // The INT2 line; true is asserted.
        event ExpansionInterruptRaiser? OnInterruptChanged;

        AtaBus Bus { get; }
    }
}
