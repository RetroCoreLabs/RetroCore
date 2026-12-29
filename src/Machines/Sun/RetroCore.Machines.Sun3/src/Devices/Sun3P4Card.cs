//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The screen card in the P4 connector of a Sun-3/60.
    /// </summary>
    public enum Sun3P4Card
    {
        /// <summary>
        /// No card.
        /// </summary>
        Empty = 0,

        /// <summary>
        /// The CG4: 256 colours, with a black and white overlay.
        /// </summary>
        CgFour = 1,

        /// <summary>
        /// The CG6 (GX): 256 colours, with drawing hardware.
        /// </summary>
        CgSix = 2,

        /// <summary>
        /// The CG8: 16.7 million colours, with a black and white overlay.
        /// </summary>
        CgEight = 3,
    }
}
