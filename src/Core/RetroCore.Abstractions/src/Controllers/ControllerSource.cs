//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Where a controller port takes its input from.
    /// </summary>
    /// <remarks>
    /// The values are saved in settings files. Never renumber a member.
    /// </remarks>
    public enum ControllerSource
    {
        /// <summary>
        /// Nothing: the port reads as a controller left alone (centred, no button down).
        /// </summary>
        None = 0,

        /// <summary>
        /// One host game pad, picked by its number (pad 1 is the first one plugged in).
        /// </summary>
        Pad = 1,

        /// <summary>
        /// A set of keys on the host keyboard, while the machine's keyboard joystick switch is on.
        /// </summary>
        Keyboard = 2,
    }
}
