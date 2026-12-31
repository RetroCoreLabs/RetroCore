//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Board
{
    // The chip that decides which part answers an address.
    internal enum AmigaBoardChip
    {
        // Amiga 500. The parts that Gayle brings are options.
        Gary,

        // Amiga 1200: with an IDE port. It takes the ROM away from address 0 at the first write to CIA-A.
        Gayle,

        // Amiga 4000, with RAMSEY for the fast memory of the board.
        FatGary,
    }
}
