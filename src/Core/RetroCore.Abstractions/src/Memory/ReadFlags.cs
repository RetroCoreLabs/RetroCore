//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Memory
{
    /// <summary>
    /// Legacy ReadFlags distinguishing instruction fetch from data read.
    /// Preserved for backwards compatibility with existing CPU implementations.
    /// </summary>
    [Flags]
    public enum ReadFlags
    {
        /// <summary>
        /// Regular data read
        /// </summary>
        DataRead = 1 << 0,

        /// <summary>
        /// Used when fetching instructions so we can detect difference between data and instruction fetch
        /// </summary>
        InstructionFetch = 2 << 0,

        /// <summary>
        /// Used when reading memory from debugger to avoid updating IO devices registers
        /// </summary>
        Debugger = 7 << 0
    }
}
