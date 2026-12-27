//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Keyboard
{
    /// <summary>
    /// The countries whose Amiga keyboard can be drawn.
    /// </summary>
    internal enum KeyboardCountry
    {
        American,
        British,
        Norwegian,
        Danish,

        // One keyboard for Sweden and Finland (Amiga 500 User's Manual, page C-21).
        Swedish,
    }
}
