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
    /// Bit mask for breakpoint type
    /// </summary>
    [Flags]
    public enum BreakpointType
    {
        /// <summary>Break on instruction execution at the target address.</summary>
        Execution = 0x01,
        /// <summary>Break on write to a physical memory address.</summary>
        MemoryWrite = 0x02,
        /// <summary>Break on read from a physical memory address.</summary>
        MemoryRead = 0x04,
        /// <summary>Break on read from a virtual memory address (post-MMU).</summary>
        VirtualMemoryRead = 0x08,
        /// <summary>Break on write to a virtual memory address (post-MMU).</summary>
        VirtualMemoryWrite = 0x10,
        /// <summary>Break on privilege-level shift (supervisor/user transition, etc.).</summary>
        LevelShift = 0x20,
        /// <summary>Break on read from an I/O port.</summary>
        IORead = 0x40,
        /// <summary>Break on write to an I/O port.</summary>
        IOWrite = 0x80,

        // DAP-aligned extended breakpoint types

        /// <summary>Register read access</summary>
        RegisterRead = 0x100,
        /// <summary>Register write access</summary>
        RegisterWrite = 0x200,
        /// <summary>Register read or write access (RegisterRead | RegisterWrite)</summary>
        RegisterReadWrite = 0x300,
        /// <summary>Data/memory read (DAP data breakpoint)</summary>
        DataRead = 0x400,
        /// <summary>Data/memory write (DAP data breakpoint)</summary>
        DataWrite = 0x800,
        /// <summary>Data read or write (DataRead | DataWrite)</summary>
        DataReadWrite = 0xC00,
        /// <summary>Value change detection</summary>
        ValueChange = 0x1000,
        /// <summary>Conditional breakpoint with expression</summary>
        ConditionalBreakpoint = 0x2000,

        /// <summary>All breakpoint types (used as a mask for "any kind").</summary>
        ALL = 0x3FFF
    }
}
