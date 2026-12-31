//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// The ways of counting clocks one CPU model has.
    /// </summary>
    [Flags]
    public enum CpuTimings
    {
        /// <summary>
        /// No way at all. Not allowed for a CPU.
        /// </summary>
        None = 0,

        /// <summary>
        /// It can do <see cref="CpuTiming.Accurate"/>.
        /// </summary>
        Accurate = 1,

        /// <summary>
        /// It can do <see cref="CpuTiming.Normal"/>.
        /// </summary>
        Normal = 2,

        /// <summary>
        /// It can do <see cref="CpuTiming.Fast"/>.
        /// </summary>
        Fast = 4,
    }
}
