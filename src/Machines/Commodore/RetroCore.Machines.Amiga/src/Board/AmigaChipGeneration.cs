//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Board
{
    // Which Agnus and Denise a model has. The names are Commodore's.
    internal enum AmigaChipGeneration
    {
        // Agnus 8371 and Denise 8362.
        Original,

        // Agnus 8372B and Denise 8373.
        Enhanced,

        // Alice and Lisa.
        Advanced
    }
}
