//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Thrown by an <see cref="RetroCore.Abstractions.ISystemBus"/>
    /// implementation when the MC68K accesses an unmapped or otherwise invalid
    /// physical address.
    /// </summary>
    /// <remarks>
    /// Caught inside <see cref="MC68KCpu"/>'s execute loop, which converts it into
    /// a bus-error vector (vector 2) with a properly-formatted exception stack
    /// frame (short for 68000, long for 68010+, group-0 for 68020+).
    ///
    /// Inlined in the CPU package rather than promoted to
    /// <c>RetroCore.Abstractions</c> because MC68K is the only
    /// CPU today that takes a precise bus-error vector. Other CPUs either don't
    /// trap the condition at all (8080, Z80) or use architecture-specific
    /// signals (SPARC data-access exception). Promote when a second CPU needs
    /// the same exact contract.
    /// </remarks>
    public class BusErrorException : Exception
    {
        /// <summary>Address that caused the bus error.</summary>
        public uint Address { get; }

        /// <summary>True if the access was a read, false if it was a write.</summary>
        public bool IsRead { get; }

        /// <summary>Construct a bus error for the given address + direction.</summary>
        public BusErrorException(uint address, bool isRead)
            : base($"Bus error at ${address:X8} ({(isRead ? "read" : "write")})")
        {
            Address = address;
            IsRead = isRead;
        }
    }
}
