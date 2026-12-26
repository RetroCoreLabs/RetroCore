//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Controllers
{
    /// <summary>
    /// The four joystick directions, one bit each.
    /// </summary>
    [Flags]
    public enum ControllerDirections : byte
    {
        /// <summary>
        /// No direction.
        /// </summary>
        None = 0,

        /// <summary>
        /// Up (the stick pushed away from the player).
        /// </summary>
        Up = 1 << 0,

        /// <summary>
        /// Down (the stick pulled towards the player).
        /// </summary>
        Down = 1 << 1,

        /// <summary>
        /// Left.
        /// </summary>
        Left = 1 << 2,

        /// <summary>
        /// Right.
        /// </summary>
        Right = 1 << 3,

        /// <summary>
        /// All four directions.
        /// </summary>
        All = Up | Down | Left | Right,
    }
}
