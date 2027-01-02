//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Cassette
{
    /// <summary>
    /// The ROM tape routines <see cref="CasRomQuickLoader"/> can do in one step.
    /// </summary>
    [Flags]
    public enum CasRomSteps
    {
        /// <summary>
        /// None.
        /// </summary>
        None = 0,

        /// <summary>
        /// The read of one bit.
        /// </summary>
        Bit = 1 << 0,

        /// <summary>
        /// The read of one byte.
        /// </summary>
        Byte = 1 << 1,

        /// <summary>
        /// The wait after the motor is switched on.
        /// </summary>
        MotorDelay = 1 << 2,

        /// <summary>
        /// The search for the leader.
        /// </summary>
        Leader = 1 << 3,

        /// <summary>
        /// All four.
        /// </summary>
        All = Bit | Byte | MotorDelay | Leader,
    }
}
