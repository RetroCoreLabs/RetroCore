//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// Which of a game pad's two sticks, or two triggers, is meant.
    /// </summary>
    public enum GamepadSide
    {
        /// <summary>
        /// The left stick or the left trigger.
        /// </summary>
        Left = 0,

        /// <summary>
        /// The right stick or the right trigger.
        /// </summary>
        Right = 1,
    }
}
