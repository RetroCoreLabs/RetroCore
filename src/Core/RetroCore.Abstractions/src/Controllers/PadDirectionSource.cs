//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Which part of a game pad moves a controller port's stick.
    /// </summary>
    /// <remarks>
    /// The values are saved in settings files. Never renumber a member.
    /// </remarks>
    public enum PadDirectionSource
    {
        /// <summary>
        /// Both the left stick and the d-pad; a d-pad press wins over the stick.
        /// </summary>
        StickAndDPad = 0,

        /// <summary>
        /// The left stick only.
        /// </summary>
        Stick = 1,

        /// <summary>
        /// The d-pad only.
        /// </summary>
        DPad = 2,
    }
}
