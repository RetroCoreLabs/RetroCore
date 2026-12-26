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
    /// Class defining a breakpoint
    /// </summary>
    public class BreakPoint
    {
        /// <summary>Target address (interpretation depends on <see cref="type"/>).</summary>
        public uint address;
        /// <summary>Kind of access the breakpoint should match.</summary>
        public BreakpointType type;
        /// <summary>Free-form description shown in the debugger UI.</summary>
        public string? description;
    }
}
